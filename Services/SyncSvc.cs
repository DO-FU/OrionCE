using System;
using System.Collections.Generic;
using System.Data.Common;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using MySqlConnector;
using Npgsql;
using OrionCE.Bridge;
using OrionCE.Core;

namespace OrionCE.Services
{
    public sealed class SyncCfg
    {
        internal SyncCfg Snapshot() => (SyncCfg)MemberwiseClone();
        public int Provider { get; set; }
        public string Host { get; set; } = "127.0.0.1";
        public int Port { get; set; } = 5432;
        public string Database { get; set; } = string.Empty;
        public string User { get; set; } = string.Empty;
        public string Vault { get; set; } = "default";
        public bool UseSsl { get; set; }
        public string ConnUrl { get; set; } = string.Empty;
    }

    public sealed record SyncRes(bool Ok, int UpCount, int DownCount, string Msg);

    public sealed class SyncSvc
    {
        private sealed record SyncItem(string Kind, string Title, string Url);

        public static string DefaultSqlitePath() => Path.Combine(PortableEnv.DataDir, "orionce_sync.db");

        private static string LocalSqlitePath(string raw)
        {
            string path = (raw ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(path))
                throw new ArgumentException("Ruta SQLite vacía.");
            if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal)
                || path.StartsWith("\\\\?\\", StringComparison.Ordinal) || path.StartsWith("\\\\.\\", StringComparison.Ordinal))
                throw new ArgumentException("No se permiten rutas UNC ni de dispositivo para SQLite.");
            if (!Path.IsPathFullyQualified(path))
                throw new ArgumentException("La ruta SQLite debe ser absoluta.");
            return path;
        }

        public static DbConnection Connect(SyncCfg cfg, string dbPass)
        {
            if (!string.IsNullOrWhiteSpace(cfg.ConnUrl))
                return ConnectByUrl(cfg.ConnUrl.Trim(), dbPass);

            if (cfg.Provider == 0)
            {
                string dbFile = LocalSqlitePath(string.IsNullOrWhiteSpace(cfg.Database)
                    ? DefaultSqlitePath()
                    : cfg.Database);
                string? dir = Path.GetDirectoryName(dbFile);
                if (!string.IsNullOrEmpty(dir))
                    _ = Directory.CreateDirectory(dir);
                var sb = new SqliteConnectionStringBuilder
                {
                    DataSource = dbFile,
                    Pooling = false,
                    DefaultTimeout = 10
                };
                return new SqliteConnection(sb.ToString());
            }

            string host = cfg.Host.Trim();
            string dbName = cfg.Database.Trim();
            string user = cfg.User.Trim();
            if (string.IsNullOrEmpty(host) || string.IsNullOrEmpty(dbName) || string.IsNullOrEmpty(user))
                throw new ArgumentException("Completa host, base de datos y usuario.");

            if (cfg.Provider == 1)
            {
                int port = cfg.Port > 0 ? cfg.Port : 5432;
                var pg = new NpgsqlConnectionStringBuilder
                {
                    Host = host,
                    Port = port,
                    Database = dbName,
                    Username = user,
                    Password = dbPass,
                    SslMode = SslMode.VerifyFull,
                    Timeout = 10,
                    Pooling = false
                };
                return new NpgsqlConnection(pg.ToString());
            }

            if (cfg.Provider == 2)
            {
                int port = cfg.Port > 0 ? cfg.Port : 3306;
                var my = new MySqlConnectionStringBuilder
                {
                    Server = host,
                    Port = (uint)port,
                    Database = dbName,
                    UserID = user,
                    Password = dbPass,
                    SslMode = MySqlSslMode.VerifyFull,
                    ConnectionTimeout = 10,
                    Pooling = false
                };
                return new MySqlConnection(my.ConnectionString);
            }

            throw new ArgumentException("Proveedor de base de datos no válido.");
        }

        private static DbConnection ConnectByUrl(string url, string fallbackPass)
        {
            if (!url.Contains("://", StringComparison.Ordinal))
            {
                string local = LocalSqlitePath(url);
                string? dir = Path.GetDirectoryName(local);
                if (!string.IsNullOrEmpty(dir)) _ = Directory.CreateDirectory(dir);
                return new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = local, Pooling = false, DefaultTimeout = 10 }.ToString());
            }

            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
                throw new ArgumentException("URL de conexión DB inválida.");

            string sch = uri.Scheme.ToLowerInvariant();
            if (sch == "sqlite" || sch == "file")
            {
                if (!string.IsNullOrEmpty(uri.Host) && !string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("SQLite solo admite archivos locales.");
                string path = Uri.UnescapeDataString(uri.LocalPath);
                if (OperatingSystem.IsWindows() && path.Length > 2 && path[0] == '/' && path[2] == ':')
                    path = path[1..];
                path = LocalSqlitePath(path);
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) _ = Directory.CreateDirectory(dir);
                return new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false, DefaultTimeout = 10 }.ToString());
            }

            string[] ui = uri.UserInfo.Split(':', 2);
            string usr = ui.Length > 0 ? Uri.UnescapeDataString(ui[0]) : string.Empty;
            string pwd = ui.Length > 1 ? Uri.UnescapeDataString(ui[1]) : fallbackPass;
            string db = uri.AbsolutePath.TrimStart('/');

            if (sch is "postgres" or "postgresql")
            {
                var pg = new NpgsqlConnectionStringBuilder
                {
                    Host = uri.Host,
                    Port = uri.Port > 0 ? uri.Port : 5432,
                    Database = db,
                    Username = usr,
                    Password = pwd,
                    SslMode = SslMode.VerifyFull,
                    Timeout = 10,
                    Pooling = false
                };
                return new NpgsqlConnection(pg.ToString());
            }

            if (sch is "mysql" or "mariadb")
            {
                var my = new MySqlConnectionStringBuilder
                {
                    Server = uri.Host,
                    Port = (uint)(uri.Port > 0 ? uri.Port : 3306),
                    Database = db,
                    UserID = usr,
                    Password = pwd,
                    SslMode = MySqlSslMode.VerifyFull,
                    ConnectionTimeout = 10,
                    Pooling = false
                };
                return new MySqlConnection(my.ConnectionString);
            }

            throw new ArgumentException($"Esquema DB no soportado: {uri.Scheme}");
        }

        // ONLY RETRY LOCKS BEFORE THE TRANSACTION. NEVER REPLAY A WRITE OR COMMIT.
        private static async Task<T> WithRetry<T>(Func<Task<T>> action, int seconds, CancellationToken token)
        {
            long until = Environment.TickCount64 + seconds * 1000L;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                try { return await action(); }
                catch (SqliteException ex) when (ex.SqliteErrorCode is 5 or 6 && Environment.TickCount64 < until)
                {
                    await Task.Delay(50, token);
                }
            }
        }

        private static async Task OpenAsync(DbConnection db, CancellationToken token)
        {
            if (db is SqliteConnection local) local.DefaultTimeout = 1;
            await WithRetry(async () =>
            {
                await db.OpenAsync(token);
                return true;
            }, 10, token);
            await EnsureSchema(db, token);
        }

        private static async Task EnsureSchema(DbConnection db, CancellationToken token)
        {
            // CREATE PORTABLE SYNC TABLE AUTOMATICALLY WHEN CONNECTING
            using DbCommand cmd = db.CreateCommand();
            cmd.CommandTimeout = db is SqliteConnection ? 1 : 20;
            cmd.CommandText = "SELECT 1";
            if (Convert.ToInt32(await WithRetry(() => cmd.ExecuteScalarAsync(token), 20, token)) != 1)
                throw new IOException("No respondió SELECT 1");

            cmd.CommandText =
                "CREATE TABLE IF NOT EXISTS orionce_sync_v1 (" +
                "vault VARCHAR(64) NOT NULL, " +
                "item VARCHAR(64) NOT NULL, " +
                "payload TEXT NOT NULL, " +
                "updated_utc BIGINT NOT NULL, " +
                "PRIMARY KEY(vault, item))";
            _ = await WithRetry(() => cmd.ExecuteNonQueryAsync(token), 20, token);
        }

        private static readonly SemaphoreSlim syncGate = new(1, 1);

        private static readonly ManualResetEventSlim dbIdle = new(true);

        // THE SYNC GATE ALLOWS ONE WORKER. SIGNAL BEFORE RESUMING ON WPF.
        private static Task<T> RunWorker<T>(Func<Task<T>> work)
        {
            dbIdle.Reset();
            return Task.Run(async () =>
            {
                try { return await work(); }
                finally { dbIdle.Set(); }
            });
        }

        internal static bool WaitForWorker() => dbIdle.Wait(TimeSpan.FromSeconds(3));

        public static async Task<SyncRes> TestAndInitAsync(SyncCfg cfg, string dbPass, CancellationToken token = default)
        {
            if (!syncGate.Wait(0)) return Busy();
            try { return await TestAsync(cfg.Snapshot(), dbPass, token); }
            finally { syncGate.Release(); }
        }

        private static SyncRes Busy() => new(false, 0, 0, "Sincronización en curso.");

        private static Task<SyncRes> TestAsync(SyncCfg cfg, string dbPass, CancellationToken token)
        {
            return RunWorker(async () =>
            {
                try
                {
                    token.ThrowIfCancellationRequested();
                    using DbConnection db = Connect(cfg, dbPass);
                    await OpenAsync(db, token);
                    return new SyncRes(true, 0, 0, "Conexión exitosa y tabla orionce_sync_v1 verificada/creada.");
                }
                catch (Exception ex)
                {
                    return new SyncRes(false, 0, 0, $"Error de conexión: {ex.Message}");
                }
            });
        }

        public static async Task<SyncRes> MergeAsync(SyncCfg cfg, string dbPass, string secret, long profId, CancellationToken token = default)
        {
            if (!syncGate.Wait(0)) return Busy();
            try { return await MergeProfileAsync(cfg.Snapshot(), dbPass, secret, profId, token); }
            finally { syncGate.Release(); }
        }

        private static async Task<SyncRes> MergeProfileAsync(SyncCfg cfg, string dbPass, string secret, long profId, CancellationToken token)
        {
            if (secret.Length < 16 || string.IsNullOrWhiteSpace(cfg.Vault))
                return new SyncRes(false, 0, 0, "Ingresa una bóveda y clave de cifrado (mínimo 16 caracteres).");

            List<SyncItem> localBm = new();
            List<SyncItem> localHi = new();
            foreach (var b in NativeApi.ReadBookmarks(profId))
            {
                if (!string.IsNullOrWhiteSpace(b.Url))
                    localBm.Add(new SyncItem("bookmark", b.Name, b.Url));
            }
            int hiMax = 300;
            foreach (var h in NativeApi.ReadHistory(profId))
            {
                if (localHi.Count >= hiMax) break;
                if (!string.IsNullOrWhiteSpace(h.Url))
                    localHi.Add(new SyncItem("history", h.Title, h.Url));
            }

            List<SyncItem> localAll = new(localBm.Count + localHi.Count);
            localAll.AddRange(localBm);
            localAll.AddRange(localHi);

            (bool ok, int upCnt, List<SyncItem> remote, string err) = await RunWorker(() => MergeRemote(cfg, dbPass, secret, localAll, token));
            if (!ok)
                return new SyncRes(false, 0, 0, err);

            // IMPORT REMOTE ITEMS NOT ALREADY PRESENT IN LOCAL PROFILE
            var knownBm = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var b in localBm) _ = knownBm.Add(b.Url);

            var knownHi = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var h in localHi) _ = knownHi.Add(h.Url);

            int downCnt = 0;
            int batch = 0;
            foreach (SyncItem item in remote)
            {
                // KEEP NATIVE PROFILE WRITES ON THE DISPATCHER IN SHORT BATCHES.
                if (++batch % 32 == 0)
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                if (token.IsCancellationRequested) return new(false, upCnt, downCnt, "Sincronización cancelada.");
                if (item.Kind == "bookmark" && knownBm.Add(item.Url))
                {
                    if (NativeApi.CreateBookmark(profId, item.Title, item.Url, 0) > 0)
                        downCnt++;
                }
                else if (item.Kind == "history" && knownHi.Add(item.Url))
                {
                    NativeApi.AddHistoryEntry(profId, item.Url, item.Title);
                    downCnt++;
                }
            }

            return new SyncRes(true, upCnt, downCnt, $"Sincronización completa: {upCnt} subidos, {downCnt} descargados.");
        }

        private static async Task<(bool Ok, int UpCnt, List<SyncItem> Remote, string Err)> MergeRemote(
            SyncCfg cfg,
            string dbPass,
            string secret,
            List<SyncItem> local, CancellationToken token)
        {
            byte[] salt = SHA256.HashData(Encoding.UTF8.GetBytes("OrionCE-Sync-v1/" + cfg.Vault.Trim()));
            byte[] key = Rfc2898DeriveBytes.Pbkdf2(secret, salt, 210000, HashAlgorithmName.SHA256, 64);

            try
            {
                using DbConnection db = Connect(cfg, dbPass);
                token.ThrowIfCancellationRequested();
                await OpenAsync(db, token);

                token.ThrowIfCancellationRequested();
                using DbTransaction tx = await WithRetry(() => db.BeginTransactionAsync(token).AsTask(), 10, token);
                token.ThrowIfCancellationRequested();
                using DbCommand cmd = db.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandTimeout = db is SqliteConnection ? 1 : 30;

                using var aes = new AesGcm(key.AsSpan(0, 32), 16);
                string ItemId(SyncItem s) => Convert.ToHexString(
                    HMACSHA256.HashData(key.AsSpan(32, 32), Encoding.UTF8.GetBytes($"{s.Kind}|{s.Url}")));

                var remote = new List<SyncItem>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                string vaultHex = Convert.ToHexString(salt);

                AddParam(cmd, "@vault", vaultHex);
                cmd.CommandText = "SELECT item, payload FROM orionce_sync_v1 WHERE vault=@vault LIMIT 10000";
                using (DbDataReader rdr = await cmd.ExecuteReaderAsync(token))
                {
                    while (await rdr.ReadAsync(token))
                    {
                        token.ThrowIfCancellationRequested();
                        string id = rdr.GetString(0);
                        string enc = rdr.GetString(1);
                        byte[] raw = Convert.FromBase64String(enc);
                        if (raw.Length < 28) continue;

                        byte[] plain = new byte[raw.Length - 28];
                        aes.Decrypt(raw.AsSpan(0, 12), raw.AsSpan(28), raw.AsSpan(12, 16), plain, Encoding.ASCII.GetBytes(id));
                        SyncItem? item = JsonSerializer.Deserialize<SyncItem>(plain);
                        if (item != null && IsValidItem(item) && seen.Add(id))
                            remote.Add(item);
                    }
                }

                string conflict = db is MySqlConnection
                    ? " ON DUPLICATE KEY UPDATE payload=VALUES(payload), updated_utc=VALUES(updated_utc)"
                    : " ON CONFLICT(vault, item) DO UPDATE SET payload=excluded.payload, updated_utc=excluded.updated_utc";
                cmd.CommandText = "INSERT INTO orionce_sync_v1 (vault, item, payload, updated_utc) VALUES (@vault, @item, @payload, @ts)" + conflict;
                DbParameter pItem = AddParam(cmd, "@item", string.Empty);
                DbParameter pPay = AddParam(cmd, "@payload", string.Empty);
                DbParameter pTs = AddParam(cmd, "@ts", DateTimeOffset.UtcNow.ToUnixTimeSeconds());

                int upCnt = 0;
                long nowTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                foreach (SyncItem item in local)
                {
                    token.ThrowIfCancellationRequested();
                    if (!IsValidItem(item)) continue;
                    string id = ItemId(item);
                    if (!seen.Add(id)) continue;

                    byte[] plain = JsonSerializer.SerializeToUtf8Bytes(item);
                    byte[] raw = new byte[28 + plain.Length];
                    RandomNumberGenerator.Fill(raw.AsSpan(0, 12));
                    aes.Encrypt(raw.AsSpan(0, 12), plain, raw.AsSpan(28), raw.AsSpan(12, 16), Encoding.ASCII.GetBytes(id));

                    pItem.Value = id;
                    pPay.Value = Convert.ToBase64String(raw);
                    pTs.Value = nowTs;
                    _ = await cmd.ExecuteNonQueryAsync(token);
                    upCnt++;
                }

                token.ThrowIfCancellationRequested();
                await tx.CommitAsync(token);
                return (true, upCnt, remote, string.Empty);
            }
            catch (Exception ex)
            {
                return (false, 0, new List<SyncItem>(), $"Error de sincronización: {ex.Message}");
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }

        private static DbParameter AddParam(DbCommand cmd, string name, object val)
        {
            DbParameter p = cmd.CreateParameter();
            p.ParameterName = name;
            p.Value = val;
            _ = cmd.Parameters.Add(p);
            return p;
        }

        private static bool IsValidItem(SyncItem item)
        {
            return item.Kind is "bookmark" or "history"
                && item.Title.Length <= 4096 && item.Url.Length <= 8192
                && Uri.TryCreate(item.Url, UriKind.Absolute, out Uri? u)
                && (u.Scheme is "http" or "https")
                && !string.IsNullOrEmpty(u.Host) && string.IsNullOrEmpty(u.UserInfo);
        }
    }
}

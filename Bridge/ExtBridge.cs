using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using OrionCE.Core;

namespace OrionCE.Bridge
{
    public sealed record ExtMsg(string ExtId, string Action, string Payload);

    public sealed record XpiMeta(
        string Name,
        string Version,
        string Desc,
        string GeckoId,
        int ScriptCnt,
        long SizeBytes,
        string IconRel,
        string PopupRel,
        string OptRel,
        List<string> Perms);

    public sealed class ExtBridge : IDisposable
    {
        private readonly Channel<ExtMsg> msgChan;
        private readonly CancellationTokenSource cts;

        public ExtBridge()
        {
            // ISOLATED ASYNC CHANNEL FOR EXTENSION SCRIPT MESSAGES
            msgChan = Channel.CreateUnbounded<ExtMsg>(new UnboundedChannelOptions
            {
                SingleReader = true,
                SingleWriter = false
            });
            cts = new CancellationTokenSource();
            _ = ProcessLoop(cts.Token);
        }

        public void PostMessage(ExtMsg msg)
        {
            _ = msgChan.Writer.TryWrite(msg);
        }

        private async Task ProcessLoop(CancellationToken tok)
        {
            try
            {
                await foreach (ExtMsg msg in msgChan.Reader.ReadAllAsync(tok))
                {
                    // DISPATCH EXTENSION RUNTIME EVENTS ASYNCHRONOUSLY OFF UI THREAD
                    if (string.IsNullOrEmpty(msg.ExtId)) continue;
                    await Task.Yield();
                }
            }
            catch (OperationCanceledException)
            {
                // SHUTDOWN CANCELLATION EXPECTED
            }
        }

        public static ZipArchive OpenPkgZip(string pkgPath)
        {
            var fs = new FileStream(pkgPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            try
            {
                Span<byte> hdr = stackalloc byte[16];
                int n = fs.Read(hdr);
                long offset = 0;

                if (n >= 12 && hdr[0] == 'C' && hdr[1] == 'r' && hdr[2] == '2' && hdr[3] == '4')
                {
                    uint ver = BitConverter.ToUInt32(hdr.Slice(4, 4));
                    if (ver == 2 && n >= 16)
                    {
                        uint pubLen = BitConverter.ToUInt32(hdr.Slice(8, 4));
                        uint sigLen = BitConverter.ToUInt32(hdr.Slice(12, 4));
                        offset = 16L + pubLen + sigLen;
                    }
                    else if (ver == 3)
                    {
                        uint hdrLen = BitConverter.ToUInt32(hdr.Slice(8, 4));
                        offset = 12L + hdrLen;
                    }
                }

                fs.Position = Math.Min(offset, fs.Length);
                return new ZipArchive(fs, ZipArchiveMode.Read, false);
            }
            catch
            {
                fs.Dispose();
                throw;
            }
        }

        public static string ExtractCrxToZip(string crxPath)
        {
            string dstZip = Path.Combine(
                PortableEnv.ExtDir,
                SanitizeDirName(Path.GetFileNameWithoutExtension(crxPath)) + ".zip");
            Directory.CreateDirectory(PortableEnv.ExtDir);
            using var src = new FileStream(crxPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            Span<byte> hdr = stackalloc byte[16];
            int n = src.Read(hdr);
            long offset = 0;

            if (n >= 12 && hdr[0] == 'C' && hdr[1] == 'r' && hdr[2] == '2' && hdr[3] == '4')
            {
                uint ver = BitConverter.ToUInt32(hdr.Slice(4, 4));
                if (ver == 2 && n >= 16)
                    offset = 16L + BitConverter.ToUInt32(hdr.Slice(8, 4)) + BitConverter.ToUInt32(hdr.Slice(12, 4));
                else if (ver == 3)
                    offset = 12L + BitConverter.ToUInt32(hdr.Slice(8, 4));
            }

            src.Position = Math.Min(offset, src.Length);
            using var dst = new FileStream(dstZip, FileMode.Create, FileAccess.Write, FileShare.None);
            src.CopyTo(dst);
            return dstZip;
        }

        public static XpiMeta ParseXpiManifest(string xpiPath)
        {
            string fallback = Path.GetFileNameWithoutExtension(xpiPath);
            long sizeBytes = File.Exists(xpiPath) ? new FileInfo(xpiPath).Length : 0;
            using ZipArchive zip = OpenPkgZip(xpiPath);
            ZipArchiveEntry? entry = zip.GetEntry("manifest.json");
            if (entry == null)
                return new XpiMeta(fallback, "1.0.0", string.Empty, fallback, 0, sizeBytes, string.Empty, string.Empty, string.Empty, new());

            using Stream stm = entry.Open();
            return ParseManifestStream(stm, fallback, sizeBytes);
        }

        public static XpiMeta ParseManifestFile(string manPath, string fallback, long sizeBytes)
        {
            using FileStream fs = File.OpenRead(manPath);
            return ParseManifestStream(fs, fallback, sizeBytes);
        }

        private static XpiMeta ParseManifestStream(Stream stm, string fallback, long sizeBytes)
        {
            var opt = new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            };
            using JsonDocument doc = JsonDocument.Parse(stm, opt);
            JsonElement root = doc.RootElement;

            string name = root.TryGetProperty("name", out JsonElement nEl) ? (nEl.GetString() ?? fallback) : fallback;
            string ver = root.TryGetProperty("version", out JsonElement vEl) ? (vEl.GetString() ?? "1.0.0") : "1.0.0";
            string desc = root.TryGetProperty("description", out JsonElement dEl) ? (dEl.GetString() ?? string.Empty) : string.Empty;

            string gecko = fallback;
            if (root.TryGetProperty("browser_specific_settings", out JsonElement bss)
                && bss.TryGetProperty("gecko", out JsonElement gk)
                && gk.TryGetProperty("id", out JsonElement idEl))
            {
                gecko = idEl.GetString() ?? fallback;
            }
            else if (root.TryGetProperty("applications", out JsonElement apps)
                && apps.TryGetProperty("gecko", out JsonElement gk2)
                && gk2.TryGetProperty("id", out JsonElement id2))
            {
                gecko = id2.GetString() ?? fallback;
            }

            int scCnt = 0;
            if (root.TryGetProperty("content_scripts", out JsonElement cs) && cs.ValueKind == JsonValueKind.Array)
                scCnt = cs.GetArrayLength();

            string iconRel = string.Empty;
            if (root.TryGetProperty("icons", out JsonElement icEl) && icEl.ValueKind == JsonValueKind.Object)
            {
                int bestSz = -1;
                foreach (JsonProperty p in icEl.EnumerateObject())
                {
                    if (int.TryParse(p.Name, out int sz) && sz > bestSz)
                    {
                        bestSz = sz;
                        iconRel = p.Value.GetString() ?? string.Empty;
                    }
                }
            }

            // WPF cannot decode SVG directly. Prefer a packaged action bitmap.
            if (string.IsNullOrEmpty(iconRel) || iconRel.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            {
                foreach (string key in new[] { "action", "browser_action", "page_action" })
                {
                    if (!root.TryGetProperty(key, out var action) || action.ValueKind != JsonValueKind.Object ||
                        !action.TryGetProperty("default_icon", out var icons)) continue;
                    if (icons.ValueKind == JsonValueKind.String) iconRel = icons.GetString() ?? "";
                    if (icons.ValueKind != JsonValueKind.Object) continue;
                    int best = 0;
                    foreach (var entry in icons.EnumerateObject())
                    {
                        if (!int.TryParse(entry.Name, out int size) || size <= best ||
                            entry.Value.ValueKind != JsonValueKind.String || entry.Value.GetString() is not string path ||
                            path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) continue;
                        best = size;
                        iconRel = path;
                    }
                }
            }

            string popRel = string.Empty;
            if (root.TryGetProperty("action", out JsonElement act) && act.TryGetProperty("default_popup", out JsonElement dp))
                popRel = dp.GetString() ?? string.Empty;
            else if (root.TryGetProperty("browser_action", out JsonElement bact) && bact.TryGetProperty("default_popup", out JsonElement dp2))
                popRel = dp2.GetString() ?? string.Empty;

            string optRel = string.Empty;
            if (root.TryGetProperty("options_ui", out JsonElement oui) && oui.TryGetProperty("page", out JsonElement op))
                optRel = op.GetString() ?? string.Empty;
            else if (root.TryGetProperty("options_page", out JsonElement op2))
                optRel = op2.GetString() ?? string.Empty;

            var perms = new List<string>();
            CollectPerms(root, "permissions", perms);
            CollectPerms(root, "host_permissions", perms);

            if (name.StartsWith("__MSG_", StringComparison.Ordinal))
                name = fallback;
            if (desc.StartsWith("__MSG_", StringComparison.Ordinal))
                desc = string.Empty;

            return new XpiMeta(name, ver, desc, gecko, scCnt, sizeBytes, iconRel, popRel, optRel, perms);
        }

        private static void CollectPerms(JsonElement root, string prop, List<string> list)
        {
            if (!root.TryGetProperty(prop, out JsonElement arr) || arr.ValueKind != JsonValueKind.Array) return;
            foreach (JsonElement item in arr.EnumerateArray())
            {
                string? s = item.GetString();
                if (!string.IsNullOrWhiteSpace(s) && !list.Contains(s))
                    list.Add(s);
            }
        }

        public static string UnpackXpi(string xpiPath, string safeKey)
        {
            // EXTRACT XPI, CRX OR ZIP CONTENTS TO PORTABLE UNPACKED DIRECTORY
            string dstDir = Path.Combine(PortableEnv.ExtDir, "Unpacked", SanitizeDirName(safeKey));
            try
            {
                Directory.CreateDirectory(dstDir);
                using ZipArchive zip = OpenPkgZip(xpiPath);
                zip.ExtractToDirectory(dstDir, true);
                return dstDir;
            }
            catch (Exception ex)
            {
                Program.Log($"UNPACK PKG ERROR: {ex.Message}");
                return string.Empty;
            }
        }

        public static BitmapImage? LoadExtIcon(string unpackDir, string iconRel)
        {
            if (string.IsNullOrEmpty(unpackDir) || string.IsNullOrEmpty(iconRel)) return null;
            try
            {
                string full = Path.GetFullPath(Path.Combine(unpackDir, iconRel.TrimStart('/', '\\')));
                string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(unpackDir)) + Path.DirectorySeparatorChar;
                if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(full)) return null;
                if (full.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) return null;

                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 64;
                bmp.UriSource = new Uri(full, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        }

        public static string SanitizeDirName(string raw)
        {
            var sb = new StringBuilder(raw.Length);
            foreach (char ch in raw)
                sb.Append(char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' ? ch : '_');
            return sb.ToString();
        }

        public async Task<string> InstallXpiAsync(long profileId, string xpiPath, string? iconUrl = null, string? srcUrl = null)
        {
            try
            {
                // ALLOW THIRD-PARTY FIREFOX AND CHROMIUM EXTENSIONS ON THIS PROFILE
                NativeApi.SetSetting(
                    profileId,
                    "settings::advanced::allow_installation_of_3rd_party_firefox_extensions",
                    "settings::advanced",
                    "allow_installation_of_3rd_party_firefox_extensions",
                    "boolean",
                    "1",
                    "0");
                NativeApi.SetSetting(
                    profileId,
                    "settings::advanced::allow_installation_of_3rd_party_chrome_extensions",
                    "settings::advanced",
                    "allow_installation_of_3rd_party_chrome_extensions",
                    "boolean",
                    "1",
                    "0");

                bool isCrx = xpiPath.EndsWith(".crx", StringComparison.OrdinalIgnoreCase);
                var (pkgZip, meta) = await Task.Run(() =>
                {
                    string file = isCrx ? ExtractCrxToZip(xpiPath) : xpiPath;
                    return (file, ParseXpiManifest(file));
                });
                bool isChrome = isCrx || (xpiPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && string.Equals(meta.GeckoId, Path.GetFileNameWithoutExtension(xpiPath), StringComparison.OrdinalIgnoreCase));
                string webType = isChrome ? "chrome" : "firefox";
                string webId = isChrome ? SanitizeDirName(Path.GetFileNameWithoutExtension(xpiPath)) : string.Empty;

                string id = NativeApi.InstallExtension(
                    profileId,
                    meta.Name,
                    meta.Name,
                    meta.Desc,
                    srcUrl ?? string.Empty,
                    webType,
                    webId,
                    isChrome ? string.Empty : meta.GeckoId,
                    iconUrl ?? string.Empty,
                    meta.Version,
                    0,
                    pkgZip);

                Program.Log($"INSTALL PKG ({webType}): name='{meta.Name}' path='{pkgZip}' -> id='{id}'");

                if (string.IsNullOrEmpty(id))
                {
                    foreach (var row in NativeApi.ReadExtensions(profileId))
                    {
                        if (string.Equals(row.Name, meta.Name, StringComparison.OrdinalIgnoreCase))
                        {
                            id = row.Id;
                            Program.Log($"INSTALL XPI MATCHED EXISTING: id='{id}'");
                            break;
                        }
                    }
                }

                string unpackKey = string.IsNullOrEmpty(id) ? meta.Name : id;
                _ = await Task.Run(() => UnpackXpi(xpiPath, unpackKey));
                return id;
            }
            catch (Exception ex)
            {
                Program.Log($"INSTALL XPI ERROR: {ex}");
                return string.Empty;
            }
        }

        public void Dispose()
        {
            _ = msgChan.Writer.TryComplete();
            cts.Cancel();
            cts.Dispose();
        }
    }
}

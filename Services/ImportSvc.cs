using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using OrionCE.Bridge;

namespace OrionCE.Services
{
    public sealed record ImportOpts(bool Bookmarks, bool History, bool Search, ThemeSvc? Theme = null, string? SourceProfile = null);
    public sealed record ImportRes(bool Ok, int Added, int Skipped, string Msg);

    public static class ImportSvc
    {
        public static List<string> FindProfiles(string browser)
        {
            string local = Core.PortableEnv.WindowsLocalData;
            string root = browser switch
            {
                "Firefox" => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Mozilla", "Firefox", "Profiles"),
                "Edge" => Path.Combine(local, "Microsoft", "Edge", "User Data"),
                "Chrome" => Path.Combine(local, "Google", "Chrome", "User Data"),
                "Brave" => Path.Combine(local, "BraveSoftware", "Brave-Browser", "User Data"),
                _ => ""
            };
#if MEDIA_QA
            if (Environment.GetEnvironmentVariable("ORION_TEST_IMPORT") == "1")
                return new() { Path.Combine(Core.PortableEnv.DataDir, "MockBrowser") };
#endif
            var result = new List<string>();
            try
            {
                if (!Directory.Exists(root)) return result;
                foreach (var path in Directory.EnumerateDirectories(root))
                {
                    string name = Path.GetFileName(path);
                    if (browser == "Firefox" ? File.Exists(Path.Combine(path, "places.sqlite"))
                        : (name == "Default" || Regex.IsMatch(name, @"^Profile \d+$")))
                        result.Add(path);
                }
                result.Sort(StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Diagnostics.Record(Incident.ImportError, ex);
            }
            return result;
        }

        public static Task<ImportRes> ImportBookmarksAsync(string browser, long profId) =>
            ImportSelectedAsync(browser, profId, new ImportOpts(true, false, false));

        public static async Task<ImportRes> ImportSelectedAsync(string browser, long profId, ImportOpts opts)
        {
            var dispatcher = System.Windows.Application.Current.Dispatcher;
            dispatcher.VerifyAccess();
            if (!opts.Bookmarks && !opts.History && !opts.Search)
                return new(false, 0, 0, "Selecciona al menos un tipo de dato para importar.");
            Diagnostics.Record(Incident.ImportStarted);
            try
            {
                bool isFf = browser == "Firefox";
                var profiles = FindProfiles(browser);
                string profDir = profiles.Find(p => p == opts.SourceProfile) ?? (opts.SourceProfile == null && profiles.Count > 0 ? profiles[0] : "");
                if (string.IsNullOrEmpty(profDir) || !Directory.Exists(profDir))
                {
                    Diagnostics.Record(Incident.ProfileMissing);
                    return new(false, 0, 0, $"No se encontró el perfil de {browser}.");
                }

                var found = new List<(string Title, string Url, string[] Path)>();
                var emptyDirs = new List<string[]>();
                var hist = new List<(string Title, string Url)>();
                string warning = "";
                string engine = await Task.Run(() =>
                {
                    void ReadSection(string name, Action read)
                    {
                        try { read(); }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or SqliteException)
                        {
                            Diagnostics.Record(Incident.ImportError, ex);
                            warning += $" No se pudo leer {name}.";
                        }
                    }
                    if (opts.Bookmarks) ReadSection("el archivo de marcadores", () =>
                    {
                        if (isFf) ReadFirefoxBookmarks(profDir, found, emptyDirs);
                        else ReadChromiumJson(Path.Combine(profDir, "Bookmarks"), found, emptyDirs);
                    });
                    if (opts.History) ReadSection("el historial", () =>
                    {
                        if (isFf) ReadFirefoxHistory(profDir, hist);
                        else ReadChromiumHistory(Path.Combine(profDir, "History"), hist);
                    });
                    return opts.Search && !isFf ? DetectChromiumSearch(Path.Combine(profDir, "Preferences")) : "";
                });

                // Native exports pump tls_run_loop() on the thread that initialized OrionCore.
                dispatcher.VerifyAccess();
                var (added, skipped, fldCnt) = (found.Count > 0 || emptyDirs.Count > 0)
                    ? await MergeBookmarksAsync(profId, found, emptyDirs)
                    : (0, 0, 0);
                int visits = hist.Count > 0 ? await MergeHistoryAsync(profId, hist) : 0;
                if (engine.Length > 0) opts.Theme?.SetSearch(engine);
                string search = !opts.Search ? "" : engine.Length > 0 ? $" Buscador {engine}." : " Buscador no detectado.";
                string fldTxt = fldCnt > 0 ? $", {fldCnt} carpetas" : "";
                Diagnostics.Record(warning.Length == 0 ? Incident.ImportCompleted : Incident.ImportPartial);
                return new(warning.Length == 0, added + visits, skipped, $"{browser} · {added} marcadores{fldTxt} ({skipped} omitidos), {visits} entradas de historial.{search}{warning}");
            }
            catch (Exception ex)
            {
                Diagnostics.Record(Incident.ImportError, ex);
                return new(false, 0, 0, $"Error al importar de {browser}. Comprueba el perfil y los archivos de origen.");
            }
        }

        public static (bool Ok, string Msg) ExportBookmarksHtml(long profId, string outPath)
        {
            try
            {
                var items = NativeApi.ReadBookmarksWithFolders(profId);
                var folders = NativeApi.ReadBookmarkFolders(profId);
                var fldMap = new Dictionary<long, List<(long Id, string Name)>>();
                foreach (var f in folders)
                {
                    if (!fldMap.TryGetValue(f.ParentId, out var kids))
                        fldMap[f.ParentId] = kids = new List<(long, string)>();
                    kids.Add((f.Id, f.Name));
                }

                var bmMap = new Dictionary<long, List<(string Name, string Url)>>();
                foreach (var b in items)
                {
                    if (string.IsNullOrWhiteSpace(b.Url)) continue;
                    if (!bmMap.TryGetValue(b.FolderId, out var list))
                        bmMap[b.FolderId] = list = new List<(string, string)>();
                    list.Add((b.Name, b.Url));
                }

                var sb = new StringBuilder();
                _ = sb.AppendLine("<!DOCTYPE NETSCAPE-Bookmark-file-1>");
                _ = sb.AppendLine("<META HTTP-EQUIV=\"Content-Type\" CONTENT=\"text/html; charset=UTF-8\">");
                _ = sb.AppendLine("<TITLE>Marcadores de OrionCE</TITLE>");
                _ = sb.AppendLine("<H1>Marcadores</H1>");
                _ = sb.AppendLine("<DL><p>");
                WriteHtmlFolder(sb, 0, 1, fldMap, bmMap, new HashSet<long>());
                _ = sb.AppendLine("</DL><p>");
                File.WriteAllText(outPath, sb.ToString(), Encoding.UTF8);
                return (true, $"Exportados {items.Count} marcadores y {folders.Count} carpetas a {Path.GetFileName(outPath)}.");
            }
            catch (Exception ex)
            {
                return (false, $"Error al exportar marcadores: {ex.Message}");
            }
        }

        private static void WriteHtmlFolder(
            StringBuilder sb,
            long parentId,
            int depth,
            Dictionary<long, List<(long Id, string Name)>> fldMap,
            Dictionary<long, List<(string Name, string Url)>> bmMap,
            HashSet<long> visited)
        {
            if (depth > 32 || !visited.Add(parentId)) return;
            string pad = new string(' ', depth * 4);

            if (bmMap.TryGetValue(parentId, out var bms))
            {
                foreach (var b in bms)
                {
                    string u = WebUtility.HtmlEncode(b.Url);
                    string t = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(b.Name) ? b.Url : b.Name);
                    _ = sb.AppendLine($"{pad}<DT><A HREF=\"{u}\">{t}</A>");
                }
            }

            if (fldMap.TryGetValue(parentId, out var kids))
            {
                foreach (var k in kids)
                {
                    string fn = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(k.Name) ? "Carpeta" : k.Name);
                    _ = sb.AppendLine($"{pad}<DT><H3>{fn}</H3>");
                    _ = sb.AppendLine($"{pad}<DL><p>");
                    WriteHtmlFolder(sb, k.Id, depth + 1, fldMap, bmMap, visited);
                    _ = sb.AppendLine($"{pad}</DL><p>");
                }
            }
        }

        public static async Task<ImportRes> ImportBookmarksHtmlAsync(string htmlPath, long profId)
        {
            try
            {
                string raw = await File.ReadAllTextAsync(htmlPath, Encoding.UTF8);
                var list = new List<(string Title, string Url, string[] Path)>();
                var emptyDirs = new List<string[]>();
                var dirStack = new Stack<string>();
                var dlHasDir = new Stack<bool>();
                string? pendingDir = null;

                // PARSE NETSCAPE BOOKMARK HTML PRESERVING NESTED H3/DL FOLDERS.
                MatchCollection tokens = Regex.Matches(
                    raw,
                    @"<h3\b[^>]*>(.*?)</h3>|<dl\b[^>]*>|</dl>|<a\b[^>]*?href=[""']([^""']+)[""'][^>]*>(.*?)</a>",
                    RegexOptions.IgnoreCase | RegexOptions.Singleline);

                foreach (Match m in tokens)
                {
                    string tag = m.Value;
                    if (tag.StartsWith("<h3", StringComparison.OrdinalIgnoreCase))
                    {
                        string name = WebUtility.HtmlDecode(Regex.Replace(m.Groups[1].Value, "<.*?>", string.Empty).Trim());
                        if (!string.IsNullOrWhiteSpace(name))
                            pendingDir = name;
                    }
                    else if (tag.StartsWith("<dl", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!string.IsNullOrWhiteSpace(pendingDir) && dirStack.Count < 32)
                        {
                            dirStack.Push(pendingDir);
                            dlHasDir.Push(true);
                            string[] curPath = dirStack.ToArray();
                            Array.Reverse(curPath);
                            emptyDirs.Add(curPath);
                            pendingDir = null;
                        }
                        else
                        {
                            dlHasDir.Push(false);
                        }
                    }
                    else if (tag.StartsWith("</dl", StringComparison.OrdinalIgnoreCase))
                    {
                        if (dlHasDir.Count > 0 && dlHasDir.Pop() && dirStack.Count > 0)
                            _ = dirStack.Pop();
                        pendingDir = null;
                    }
                    else
                    {
                        pendingDir = null;
                        string url = WebUtility.HtmlDecode(m.Groups[2].Value.Trim());
                        string title = WebUtility.HtmlDecode(Regex.Replace(m.Groups[3].Value, "<.*?>", string.Empty).Trim());
                        if (!string.IsNullOrWhiteSpace(url))
                        {
                            string[] curPath = dirStack.ToArray();
                            Array.Reverse(curPath);
                            list.Add((string.IsNullOrWhiteSpace(title) ? url : title, url, curPath));
                        }
                    }
                }

                (int added, int skip, int fldCnt) = await MergeBookmarksAsync(profId, list, emptyDirs);
                string fldTxt = fldCnt > 0 ? $" y {fldCnt} carpetas" : "";
                return new ImportRes(true, added, skip, $"Importados {added} marcadores{fldTxt} desde HTML ({skip} omitidos).");
            }
            catch (Exception ex)
            {
                Diagnostics.Record(Incident.ImportError, ex);
                return new(false, 0, 0, "No se pudo importar el archivo HTML.");
            }
        }

        public static (bool Ok, string Msg) ExportPasswordsCsv(long profId, string outPath)
        {
            try
            {
                var items = NativeApi.ReadPasswords(profId);
                var sb = new StringBuilder();
                _ = sb.AppendLine("name,url,username,password");
                foreach (var p in items)
                {
                    string nm = Uri.TryCreate(p.Url, UriKind.Absolute, out Uri? u) ? u.Host : p.Url;
                    _ = sb.AppendLine($"{CsvEsc(nm)},{CsvEsc(p.Url)},{CsvEsc(p.User)},{CsvEsc(p.Pass)}");
                }
                File.WriteAllText(outPath, sb.ToString(), Encoding.UTF8);
                return (true, $"Exportadas {items.Count} contraseñas a {Path.GetFileName(outPath)}.");
            }
            catch (Exception ex)
            {
                return (false, $"Error al exportar CSV: {ex.Message}");
            }
        }

        public static async Task<ImportRes> ImportPasswordsCsvAsync(string csvPath, long profId)
        {
            try
            {
                System.Windows.Application.Current.Dispatcher.VerifyAccess();
                using var csv = new Microsoft.VisualBasic.FileIO.TextFieldParser(csvPath, Encoding.UTF8, true)
                {
                    HasFieldsEnclosedInQuotes = true,
                    TrimWhiteSpace = false
                };
                csv.SetDelimiters(",");
                string[] header = csv.ReadFields() ?? Array.Empty<string>();
                int urlIdx = Array.FindIndex(header, h => h.Trim().ToLowerInvariant() is "url" or "origin" or "hostname" or "website");
                int usrIdx = Array.FindIndex(header, h => h.Trim().ToLowerInvariant() is "username" or "user" or "login");
                int pwdIdx = Array.FindIndex(header, h => h.Trim().ToLowerInvariant() is "password" or "pass");
                if (urlIdx < 0 || usrIdx < 0 || pwdIdx < 0)
                {
                    Diagnostics.Record(Incident.InvalidCsv);
                    return new(false, 0, 0, "El CSV debe incluir url, username y password.");
                }

                var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var e in NativeApi.ReadPasswords(profId))
                    _ = existing.Add($"{e.Url}|{e.User}");

                int added = 0;
                int skip = 0;
                int failed = 0;
                int processed = 0;
                while (!csv.EndOfData)
                {
                    if (++processed % 32 == 0) await Dispatcher.Yield(DispatcherPriority.Background);
                    string[]? cols;
                    try { cols = csv.ReadFields(); }
                    catch (Microsoft.VisualBasic.FileIO.MalformedLineException) { skip++; continue; }
                    if (cols == null || cols.Length != header.Length) { skip++; continue; }
                    string url = cols[urlIdx].Trim();
                    string usr = cols[usrIdx];
                    string pwd = cols[pwdIdx];
                    if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")
                        || uri.UserInfo.Length != 0 || string.IsNullOrWhiteSpace(usr) || pwd.Length == 0
                        || usr.Contains('\0') || pwd.Contains('\0') || !existing.Add($"{url}|{usr}"))
                    {
                        skip++;
                        continue;
                    }
                    if (NativeApi.SavePassword(profId, url, usr, pwd) > 0) added++;
                    else failed++;
                }
                Diagnostics.Record(failed == 0 ? Incident.CsvCompleted : Incident.ImportError);
                return new(failed == 0, added, skip, $"Contraseñas CSV · {added} importadas, {skip} omitidas, {failed} fallidas.");
            }
            catch (Exception ex)
            {
                Diagnostics.Record(Incident.ImportError, ex);
                return new(false, 0, 0, "No se pudo completar la importación del CSV.");
            }
        }

        private static async Task<(int Added, int Skipped, int Folders)> MergeBookmarksAsync(
            long profId,
            List<(string Title, string Url, string[] Path)> found,
            List<string[]> emptyDirs)
        {
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var b in NativeApi.ReadBookmarksWithFolders(profId))
                _ = known.Add($"{b.FolderId}|{b.Url}");

            // INDEX EXISTING FOLDERS BY (PARENTID, NAME) TO AVOID DUPLICATES.
            var dirMap = new Dictionary<(long Parent, string Name), long>();
            foreach (var f in NativeApi.ReadBookmarkFolders(profId))
            {
                string nm = f.Name.Trim();
                if (nm.Length > 0)
                    dirMap[(f.ParentId, nm.ToLowerInvariant())] = f.Id;
            }

            int createdDirs = 0;
            long EnsurePath(string[] path)
            {
                long curId = 0;
                foreach (string rawSeg in path)
                {
                    string seg = rawSeg.Trim();
                    if (seg.Length == 0) continue;
                    var key = (curId, seg.ToLowerInvariant());
                    if (dirMap.TryGetValue(key, out long hit))
                    {
                        curId = hit;
                    }
                    else
                    {
                        long nextId = NativeApi.CreateBookmarkFolder(profId, seg, curId);
                        if (nextId <= 0) break;
                        dirMap[key] = nextId;
                        curId = nextId;
                        createdDirs++;
                    }
                }
                return curId;
            }

            int processed = 0;
            foreach (string[] dirPath in emptyDirs)
            {
                if (++processed % 32 == 0) await Dispatcher.Yield(DispatcherPriority.Background);
                _ = EnsurePath(dirPath);
            }

            int added = 0;
            int skip = 0;
            foreach (var item in found)
            {
                if (++processed % 32 == 0) await Dispatcher.Yield(DispatcherPriority.Background);
                if (!Uri.TryCreate(item.Url, UriKind.Absolute, out Uri? u)
                    || (u.Scheme != "http" && u.Scheme != "https"))
                    continue;
                long fldId = EnsurePath(item.Path);
                if (known.Add($"{fldId}|{item.Url}"))
                {
                    if (NativeApi.CreateBookmark(profId, item.Title, item.Url, fldId) > 0)
                        added++;
                    else skip++;
                }
                else
                {
                    skip++;
                }
            }
            return (added, skip, createdDirs);
        }

        private static async Task<int> MergeHistoryAsync(long profId, List<(string Title, string Url)> found)
        {
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var h in NativeApi.ReadHistory(profId))
                _ = known.Add(h.Url);

            int added = 0;
            int processed = 0;
            foreach (var item in found)
            {
                if (++processed % 32 == 0) await Dispatcher.Yield(DispatcherPriority.Background);
                if (!Uri.TryCreate(item.Url, UriKind.Absolute, out Uri? u)
                    || (u.Scheme != "http" && u.Scheme != "https"))
                    continue;
                if (known.Add(item.Url))
                {
                    NativeApi.AddHistoryEntry(profId, item.Url, item.Title);
                    added++;
                }
            }
            return added;
        }

        private static string CsvEsc(string val)
        {
            string s = val ?? string.Empty;
            return s.Contains(',') || s.Contains('"') || s.Contains('\n')
                ? "\"" + s.Replace("\"", "\"\"") + "\""
                : s;
        }

        private static void ReadChromiumJson(
            string jsonPath,
            List<(string Title, string Url, string[] Path)> outList,
            List<string[]> emptyDirs)
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
            if (!doc.RootElement.TryGetProperty("roots", out JsonElement roots)) return;
            var curPath = new List<string>();
            foreach (JsonProperty prop in roots.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                WalkChromiumNode(prop.Value, curPath, 0, outList, emptyDirs);
            }
        }

        private static void WalkChromiumNode(
            JsonElement node,
            List<string> curPath,
            int depth,
            List<(string Title, string Url, string[] Path)> outList,
            List<string[]> emptyDirs)
        {
            if (node.ValueKind != JsonValueKind.Object || depth > 32) return;
            string nodeType = node.TryGetProperty("type", out JsonElement tEl) ? (tEl.GetString() ?? string.Empty) : string.Empty;
            string name = node.TryGetProperty("name", out JsonElement nEl) ? (nEl.GetString() ?? string.Empty).Trim() : string.Empty;

            if (nodeType == "url" && node.TryGetProperty("url", out JsonElement uEl))
            {
                string url = uEl.GetString() ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(url))
                    outList.Add((string.IsNullOrWhiteSpace(name) ? url : name, url, curPath.ToArray()));
                return;
            }

            bool pushed = false;
            if (nodeType == "folder" && !string.IsNullOrWhiteSpace(name))
            {
                // KEEP USER FOLDERS AND TOP-LEVEL SECTIONS WITH REAL CONTENT.
                curPath.Add(name);
                pushed = true;
                if (depth > 0) emptyDirs.Add(curPath.ToArray());
            }

            if (node.TryGetProperty("children", out JsonElement kids) && kids.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement kid in kids.EnumerateArray())
                    WalkChromiumNode(kid, curPath, depth + 1, outList, emptyDirs);
            }

            if (pushed) curPath.RemoveAt(curPath.Count - 1);
        }

        private static void ReadChromiumHistory(string histPath, List<(string Title, string Url)> outList)
        {
            if (!File.Exists(histPath)) throw new FileNotFoundException();
            string tmp = Path.Combine(Path.GetTempPath(), $"orionce_ch_{Guid.NewGuid():N}.sqlite");
            try
            {
                File.Copy(histPath, tmp, true);
                using var conn = new SqliteConnection($"Data Source={tmp};Mode=ReadOnly;Pooling=False");
                conn.Open();
                using SqliteCommand cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT title, url FROM urls WHERE url LIKE 'http%' ORDER BY last_visit_time DESC LIMIT 500";
                using SqliteDataReader rdr = cmd.ExecuteReader();
                while (rdr.Read())
                {
                    string title = rdr.IsDBNull(0) ? string.Empty : rdr.GetString(0);
                    string url = rdr.IsDBNull(1) ? string.Empty : rdr.GetString(1);
                    if (!string.IsNullOrWhiteSpace(url))
                        outList.Add((string.IsNullOrWhiteSpace(title) ? url : title, url));
                }
            }
            finally
            {
                try { File.Delete(tmp); } catch { }
            }
        }

        private static string DetectChromiumSearch(string prefPath)
        {
            if (!File.Exists(prefPath)) return string.Empty;
            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(prefPath));
                if (!doc.RootElement.TryGetProperty("default_search_provider_data", out JsonElement dsp)
                    || !dsp.TryGetProperty("template_url_data", out JsonElement tud))
                    return string.Empty;

                string txt = (tud.TryGetProperty("short_name", out JsonElement sn) ? sn.GetString() : string.Empty)
                    + " "
                    + (tud.TryGetProperty("url", out JsonElement u) ? u.GetString() : string.Empty);

                if (txt.Contains("google", StringComparison.OrdinalIgnoreCase)) return "google";
                if (txt.Contains("bing", StringComparison.OrdinalIgnoreCase)) return "bing";
                if (txt.Contains("duckduckgo", StringComparison.OrdinalIgnoreCase)) return "duckduckgo";
                if (txt.Contains("brave", StringComparison.OrdinalIgnoreCase)) return "brave";
                if (txt.Contains("startpage", StringComparison.OrdinalIgnoreCase)) return "startpage";
            }
            catch
            {
                // IGNORE UNREADABLE PREFERENCES FILE
            }
            return string.Empty;
        }

        private static void ReadFirefoxBookmarks(
            string dir,
            List<(string Title, string Url, string[] Path)> outList,
            List<string[]> emptyDirs)
        {
            string dbPath = Path.Combine(dir, "places.sqlite");
            if (!File.Exists(dbPath)) throw new FileNotFoundException();

            // COPY TO TEMP SO IMPORT WORKS EVEN WHILE FIREFOX IS RUNNING
            string tmp = Path.Combine(Path.GetTempPath(), $"orionce_ff_{Guid.NewGuid():N}.sqlite");
            try
            {
                File.Copy(dbPath, tmp, true);
                using var conn = new SqliteConnection($"Data Source={tmp};Mode=ReadOnly;Pooling=False");
                conn.Open();

                var dirs = new Dictionary<long, (long Parent, string Title)>();
                using (SqliteCommand fCmd = conn.CreateCommand())
                {
                    fCmd.CommandText = "SELECT id, parent, title FROM moz_bookmarks WHERE type = 2";
                    using SqliteDataReader fRdr = fCmd.ExecuteReader();
                    while (fRdr.Read())
                    {
                        long id = fRdr.GetInt64(0);
                        long par = fRdr.IsDBNull(1) ? 0 : fRdr.GetInt64(1);
                        string title = fRdr.IsDBNull(2) ? string.Empty : fRdr.GetString(2).Trim();
                        dirs[id] = (par, title);
                    }
                }

                string[] ResolvePath(long folderId)
                {
                    var segs = new List<string>();
                    long cur = folderId;
                    int hops = 0;
                    while (cur > 1 && hops++ < 32 && dirs.TryGetValue(cur, out var info))
                    {
                        if (!string.IsNullOrWhiteSpace(info.Title) && info.Parent > 0)
                            segs.Add(info.Title);
                        cur = info.Parent;
                    }
                    segs.Reverse();
                    return segs.ToArray();
                }

                foreach (var kv in dirs)
                {
                    if (kv.Key <= 1 || kv.Value.Parent <= 1 || string.IsNullOrWhiteSpace(kv.Value.Title)) continue;
                    string[] fp = ResolvePath(kv.Key);
                    if (fp.Length > 0) emptyDirs.Add(fp);
                }

                using SqliteCommand cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT b.title, p.url, b.parent FROM moz_bookmarks b JOIN moz_places p ON b.fk = p.id WHERE b.type = 1 AND p.url LIKE 'http%'";
                using SqliteDataReader rdr = cmd.ExecuteReader();
                while (rdr.Read())
                {
                    string title = rdr.IsDBNull(0) ? string.Empty : rdr.GetString(0);
                    string url = rdr.IsDBNull(1) ? string.Empty : rdr.GetString(1);
                    long par = rdr.IsDBNull(2) ? 0 : rdr.GetInt64(2);
                    if (!string.IsNullOrWhiteSpace(url))
                        outList.Add((string.IsNullOrWhiteSpace(title) ? url : title, url, ResolvePath(par)));
                }
            }
            finally
            {
                try { File.Delete(tmp); } catch { }
            }
        }

        private static void ReadFirefoxHistory(string dir, List<(string Title, string Url)> outList)
        {
            string dbPath = Path.Combine(dir, "places.sqlite");
            if (!File.Exists(dbPath)) throw new FileNotFoundException();

            string tmp = Path.Combine(Path.GetTempPath(), $"orionce_ffh_{Guid.NewGuid():N}.sqlite");
            try
            {
                File.Copy(dbPath, tmp, true);
                using var conn = new SqliteConnection($"Data Source={tmp};Mode=ReadOnly;Pooling=False");
                conn.Open();
                using SqliteCommand cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT title, url FROM moz_places WHERE url LIKE 'http%' AND visit_count > 0 ORDER BY last_visit_date DESC LIMIT 500";
                using SqliteDataReader rdr = cmd.ExecuteReader();
                while (rdr.Read())
                {
                    string title = rdr.IsDBNull(0) ? string.Empty : rdr.GetString(0);
                    string url = rdr.IsDBNull(1) ? string.Empty : rdr.GetString(1);
                    if (!string.IsNullOrWhiteSpace(url))
                        outList.Add((string.IsNullOrWhiteSpace(title) ? url : title, url));
                }
            }
            finally
            {
                try { File.Delete(tmp); } catch { }
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Threading;
using OrionCE.Bridge;
using OrionCE.Core;
using OrionCE.Models;

namespace OrionCE.Services
{
    public sealed class ExtSvc : IDisposable
    {
        private readonly long profId;
        private readonly ExtBridge bridge;
        private readonly ThemeSvc themeSvc;
        private readonly HttpClient http;

        public ObservableCollection<ExtItem> Installed { get; } = new();
        public ObservableCollection<ExtItem> Pinned { get; } = new();
        public ObservableCollection<ExtItem> Catalog { get; } = new();
        public string LastErr { get; private set; } = string.Empty;

        public event Action? Changed;

        public ExtSvc(long profileId, ExtBridge extBridge, ThemeSvc theme)
        {
            profId = profileId;
            bridge = extBridge;
            themeSvc = theme;
            http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd(ThemeSvc.DefUa);
        }

        private readonly System.Threading.SemaphoreSlim ioGate = new(1, 1);

        public async Task RefreshInstalledAsync()
        {
            await ioGate.WaitAsync();
            try
            {
                var rows = NativeApi.ReadExtensions(profId);
                var items = await Task.Run(() => ReadPackages(rows));
                Installed.Clear();
                Pinned.Clear();
                foreach (var item in items)
                {
                    item.IsPinned = themeSvc.Prefs.PinnedExts.Contains(item.Id);
                    if (themeSvc.Prefs.ExtPerms.TryGetValue(item.Id, out ExtPermCfg? perm))
                    {
                        item.SiteAccess = perm.SiteAccess;
                        item.AllowUserScripts = perm.UserScripts;
                        item.AllowPrivate = perm.AllowPrivate;
                        item.AllowFileUrls = perm.AllowFiles;
                    }

                    Installed.Add(item);
                    if (item.IsPinned) Pinned.Add(item);
                }
            }
            finally { ioGate.Release(); }
        }

        private static List<ExtItem> ReadPackages(List<(string Id, string Name, string Version, int Type, bool Enabled)> list)
        {
            var items = new List<ExtItem>();
            if (list.Count == 0) return items;
            var pkgList = new List<string>();
            if (Directory.Exists(PortableEnv.ExtDir))
            {
                pkgList.AddRange(Directory.GetFiles(PortableEnv.ExtDir, "*.xpi"));
                pkgList.AddRange(Directory.GetFiles(PortableEnv.ExtDir, "*.zip"));
                pkgList.AddRange(Directory.GetFiles(PortableEnv.ExtDir, "*.crx"));
            }
            string[] xpis = pkgList.ToArray();

            foreach (var row in list)
            {
                string unpDir = Path.Combine(PortableEnv.ExtDir, "Unpacked", ExtBridge.SanitizeDirName(row.Id));
                string? manPath = Path.Combine(unpDir, "manifest.json");

                if (!File.Exists(manPath))
                {
                    // MATCH AND UNPACK EXISTING XPI FOR PREVIOUSLY INSTALLED EXTENSIONS
                    foreach (string xf in xpis)
                    {
                        try
                        {
                            XpiMeta m = ExtBridge.ParseXpiManifest(xf);
                            if (string.Equals(m.Name, row.Name, StringComparison.OrdinalIgnoreCase))
                            {
                                unpDir = ExtBridge.UnpackXpi(xf, row.Id);
                                manPath = Path.Combine(unpDir, "manifest.json");
                                break;
                            }
                        }
                        catch
                        {
                            // IGNORE MALFORMED XPI ARCHIVES
                        }
                    }
                }

                XpiMeta? meta = File.Exists(manPath)
                    ? ExtBridge.ParseManifestFile(manPath, row.Name, ComputeDirBytes(unpDir))
                    : null;

                var item = new ExtItem
                {
                    Id = row.Id,
                    Name = row.Name,
                    Version = string.IsNullOrWhiteSpace(row.Version) ? (meta?.Version ?? "1.0") : row.Version,
                    TypeLabel = row.Type == 2 ? "Chrome" : "Firefox (.xpi)",
                    Scheme = row.Type == 2 ? "chrome-extension" : "moz-extension",
                    Summary = string.IsNullOrWhiteSpace(meta?.Desc) ? "Extensión Firefox (.xpi) instalada en OrionCE." : meta.Desc,
                    SizeText = meta != null && meta.SizeBytes > 0 ? FmtBytes(meta.SizeBytes) : "—",
                    UnpackDir = Directory.Exists(unpDir) ? unpDir : string.Empty,
                    Permissions = meta?.Perms ?? new List<string>(),
                    IsEnabled = row.Enabled,
                    IsInstalled = true,
                };

                if (meta != null && Directory.Exists(unpDir))
                {
                    item.IconBmp = ExtBridge.LoadExtIcon(unpDir, meta.IconRel);
                    if (!string.IsNullOrEmpty(meta.PopupRel))
                    {
                        item.PopupRel = meta.PopupRel.TrimStart('/', '\\');
                        string pf = Path.GetFullPath(Path.Combine(unpDir, item.PopupRel));
                        if (File.Exists(pf)) item.PopupPath = pf;
                    }
                    if (!string.IsNullOrEmpty(meta.OptRel))
                    {
                        item.OptionsRel = meta.OptRel.TrimStart('/', '\\');
                        string of = Path.GetFullPath(Path.Combine(unpDir, item.OptionsRel));
                        if (File.Exists(of)) item.OptionsPath = of;
                    }
                }

                items.Add(item);
            }
            return items;
        }

        private static long ComputeDirBytes(string dir)
        {
            if (!Directory.Exists(dir)) return 0;
            long sum = 0;
            foreach (string f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                sum += new FileInfo(f).Length;
            return sum;
        }

        private static string FmtBytes(long bytes)
        {
            if (bytes >= 1048576) return $"{bytes / 1048576.0:0.0} MB";
            if (bytes >= 1024) return $"{bytes / 1024.0:0} KB";
            return $"{bytes} B";
        }

        public void SaveExtPerms(ExtItem item)
        {
            themeSvc.Prefs.ExtPerms[item.Id] = new ExtPermCfg
            {
                SiteAccess = item.SiteAccess,
                UserScripts = item.AllowUserScripts,
                AllowPrivate = item.AllowPrivate,
                AllowFiles = item.AllowFileUrls
            };
            themeSvc.Save();
            Changed?.Invoke();
        }

        public async Task SearchMozillaAsync(string query, Dispatcher disp)
        {
            // QUERY MOZILLA ADD-ONS PUBLIC API DIRECTLY WITHOUT STORE REDIRECTS
            string q = string.IsNullOrWhiteSpace(query) ? "privacy" : query.Trim();
            string url = $"https://addons.mozilla.org/api/v5/addons/search/?q={Uri.EscapeDataString(q)}&app=firefox&type=extension&page_size=16";
            string json = await http.GetStringAsync(url);

            using JsonDocument doc = JsonDocument.Parse(json);
            var items = new List<ExtItem>();

            if (doc.RootElement.TryGetProperty("results", out JsonElement arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement el in arr.EnumerateArray())
                {
                    string name = ReadLocStr(el, "name");
                    string sum = ReadLocStr(el, "summary");
                    string slug = el.TryGetProperty("slug", out JsonElement sg) ? (sg.GetString() ?? string.Empty) : string.Empty;
                    string icon = el.TryGetProperty("icon_url", out JsonElement ic) ? (ic.GetString() ?? string.Empty) : string.Empty;
                    string ver = string.Empty;
                    string xpi = string.Empty;

                    if (el.TryGetProperty("current_version", out JsonElement cv))
                    {
                        ver = cv.TryGetProperty("version", out JsonElement vEl) ? (vEl.GetString() ?? string.Empty) : string.Empty;
                        if (cv.TryGetProperty("file", out JsonElement fl) && fl.TryGetProperty("url", out JsonElement uEl))
                            xpi = uEl.GetString() ?? string.Empty;
                    }

                    if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(xpi))
                    {
                        items.Add(new ExtItem
                        {
                            Slug = slug,
                            Name = name,
                            Summary = sum,
                            Version = ver,
                            IconUrl = icon,
                            XpiUrl = xpi,
                            TypeLabel = "Mozilla AMO (.xpi)"
                        });
                    }
                }
            }

            _ = disp.InvokeAsync(() =>
            {
                Catalog.Clear();
                foreach (ExtItem item in items)
                    Catalog.Add(item);
            });
        }

        public async Task<string> InstallFromCatalogAsync(ExtItem item, Dispatcher disp)
        {
            LastErr = string.Empty;
            if (!themeSvc.Prefs.AllowXpi)
            {
                LastErr = "Extensiones Firefox (.xpi) desactivadas en Configuración > Avanzado.";
                return string.Empty;
            }
            if (string.IsNullOrEmpty(item.XpiUrl)) return string.Empty;
            _ = disp.InvokeAsync(() => item.IsBusy = true);

            try
            {
                byte[] bytes = await http.GetByteArrayAsync(item.XpiUrl);
                string fileName = (string.IsNullOrEmpty(item.Slug) ? "ext" : item.Slug) + ".xpi";
                string xpiPath = Path.Combine(PortableEnv.ExtDir, fileName);
                await File.WriteAllBytesAsync(xpiPath, bytes);

                string extId = await InstallAsync(xpiPath, item.IconUrl, item.XpiUrl);
                item.IsInstalled = !string.IsNullOrEmpty(extId);
                item.IsBusy = false;
                return extId;
            }
            catch (Exception ex)
            {
                Program.Log($"INSTALL CATALOG ERROR ({item.Name}): {ex.Message}");
                _ = disp.InvokeAsync(() => item.IsBusy = false);
                return string.Empty;
            }
        }

        public async Task<string> InstallFromChromeStoreAsync(string rawInput, Dispatcher disp)
        {
            LastErr = string.Empty;
            if (!themeSvc.Prefs.AllowCrx)
            {
                LastErr = "Extensiones Chrome (.crx) desactivadas en Configuración > Avanzado.";
                return string.Empty;
            }
            Match m = Regex.Match((rawInput ?? string.Empty).Trim(), @"(?<![a-z0-9])[a-p]{32}(?![a-z0-9])");
            if (!m.Success) return string.Empty;

            string extId = m.Value;
            string crxUrl = $"https://clients2.google.com/service/update2/crx?response=redirect&prodversion=152.0.0.0&acceptformat=crx2,crx3&x=id%3D{extId}%26uc";
            try
            {
                Directory.CreateDirectory(PortableEnv.ExtDir);
                byte[] bytes = await http.GetByteArrayAsync(crxUrl);
                if (bytes.Length < 64) return string.Empty;

                string crxPath = Path.Combine(PortableEnv.ExtDir, extId + ".crx");
                await File.WriteAllBytesAsync(crxPath, bytes);

                return await InstallAsync(crxPath, null, crxUrl);
            }
            catch (Exception ex)
            {
                Program.Log($"INSTALL CWS ERROR ({extId}): {ex.Message}");
                return string.Empty;
            }
        }

        public async Task<string> InstallLocalXpiAsync(string xpiPath)
        {
            LastErr = string.Empty;
            bool isCrx = xpiPath.EndsWith(".crx", StringComparison.OrdinalIgnoreCase);
            if (isCrx && !themeSvc.Prefs.AllowCrx)
            {
                LastErr = "Extensiones Chrome (.crx) desactivadas en Configuración > Avanzado.";
                return string.Empty;
            }
            if (!isCrx && !themeSvc.Prefs.AllowXpi)
            {
                LastErr = "Extensiones Firefox (.xpi) desactivadas en Configuración > Avanzado.";
                return string.Empty;
            }
            return await InstallAsync(xpiPath);
        }

        private async Task<string> InstallAsync(string path, string? icon = null, string? url = null)
        {
            string id;
            await ioGate.WaitAsync();
            try { id = await bridge.InstallXpiAsync(profId, path, icon, url); }
            finally { ioGate.Release(); }
            await RefreshInstalledAsync();
            Changed?.Invoke();
            return id;
        }

        public void ToggleEnabled(ExtItem item, bool enabled)
        {
            NativeApi.SetExtensionEnabled(item.Id, (sbyte)(enabled ? 1 : 0));
            item.IsEnabled = enabled;
            Changed?.Invoke();
        }

        public void TogglePinned(ExtItem item)
        {
            item.IsPinned = !item.IsPinned;
            if (item.IsPinned)
            {
                if (!themeSvc.Prefs.PinnedExts.Contains(item.Id))
                    themeSvc.Prefs.PinnedExts.Add(item.Id);
                if (!Pinned.Contains(item))
                    Pinned.Add(item);
            }
            else
            {
                _ = themeSvc.Prefs.PinnedExts.Remove(item.Id);
                _ = Pinned.Remove(item);
            }
            themeSvc.Save();
        }

        public void Uninstall(ExtItem item)
        {
            NativeApi.UninstallExtension(item.Id);
            _ = Installed.Remove(item);
            _ = Pinned.Remove(item);
            _ = themeSvc.Prefs.PinnedExts.Remove(item.Id);
            _ = themeSvc.Prefs.ExtPerms.Remove(item.Id);
            themeSvc.Save();
            Changed?.Invoke();
        }

        private static string ReadLocStr(JsonElement parent, string key)
        {
            if (!parent.TryGetProperty(key, out JsonElement el)) return string.Empty;
            if (el.ValueKind == JsonValueKind.String) return el.GetString() ?? string.Empty;
            if (el.ValueKind == JsonValueKind.Object)
            {
                if (el.TryGetProperty("es", out JsonElement es)) return es.GetString() ?? string.Empty;
                if (el.TryGetProperty("en-US", out JsonElement en)) return en.GetString() ?? string.Empty;
                foreach (JsonProperty p in el.EnumerateObject())
                    return p.Value.GetString() ?? string.Empty;
            }
            return string.Empty;
        }

        public void Dispose()
        {
            http.Dispose();
        }
    }
}

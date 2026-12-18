using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OrionCE.Bridge;
using OrionCE.Controls;
using OrionCE.Core;
using OrionCE.Models;

namespace OrionCE.Services
{
    public sealed class TabSvc : IDisposable
    {
        private readonly long profId;
        private readonly bool isPriv;
        private readonly EventBus evtBus;
        private readonly ThemeSvc themeSvc;
        private readonly HttpClient http;
        private readonly Dictionary<long, TabItem> tabMap = new();
        private readonly HashSet<string> hidGrps = new(StringComparer.OrdinalIgnoreCase);
        private readonly Stack<string> closedUrls = new();
        private readonly string sessPath;
        private DispatcherTimer? sleepTmr;
        private DispatcherTimer? memTmr;
        private WebSurface? surface;
        private IntPtr winHwnd;
        private long nextId = 1;
        private long extensionWindow;
        private readonly Dictionary<long, (long Id, string Url, string Title)> extensionTabs = new();

        public void SyncExtensionTab(TabItem? tab = null)
        {
            tab ??= curTab;
            if (isPriv || tab == null || System.Windows.Application.Current is not App app ||
                app.ExtSvc.Installed.Count == 0) return;
            bool selected = tab == curTab && (Win32Api.GetForegroundWindow() == winHwnd || app.Windows.Count == 1);
            IntPtr view = tab.Host?.Hwnd ?? IntPtr.Zero;
            if (tab.IsInternal || view == IntPtr.Zero || !Uri.TryCreate(tab.Url, UriKind.Absolute, out var uri)
                || uri.Scheme is not ("https" or "http") || uri.UserInfo.Length != 0)
            {
                if (selected) NativeApi.BindExtensionTab(view, 0, 0, 1);
                if (extensionTabs.Remove(tab.Id, out var old)) NativeApi.DeleteTabs(new[] { old.Id }, 1);
                return;
            }
            if (extensionWindow == 0) extensionWindow = NativeApi.CreateOrionWindowEntry(profId, 0, 1);
            if (extensionWindow == 0) return;
            if (!extensionTabs.TryGetValue(tab.Id, out var entry))
            {
                var id = NativeApi.CreateTab(extensionWindow, tab.Url, tab.Title, (sbyte)(tab.IsPinned ? 1 : 0), 0);
                if (id == 0) return;
                entry = (id, tab.Url, tab.Title);
            }
            if (entry.Url != tab.Url) NativeApi.UpdateTabUri(entry.Id, tab.Url);
            if (entry.Title != tab.Title) NativeApi.UpdateTabName(entry.Id, tab.Title);
            extensionTabs[tab.Id] = (entry.Id, tab.Url, tab.Title);
            NativeApi.BindExtensionTab(view, extensionWindow, entry.Id, (sbyte)(selected ? 1 : 0));
        }

        private TabItem? curTab;
        private TabItem? prevTab;

        private readonly HashSet<(long Tab, string Ext)> pendingNavigation = new();

        private void NotifyNavigation(TabItem tab, bool retry = false)
        {
            if (isPriv || tab.Host == null || !extensionTabs.ContainsKey(tab.Id) ||
                System.Windows.Application.Current is not App app) return;
            foreach (var ext in app.ExtSvc.Installed)
            {
                if (!ext.IsEnabled || ext.SiteAccess != "all" || !ext.Permissions.Contains("webNavigation")) continue;
                var key = (tab.Id, ext.Id);
                if (retry && !pendingNavigation.Contains(key)) continue;
                int sent = NativeApi.NotifyExtensionNavigation(tab.Host.Hwnd, profId, ext.Id);
                if (sent == 0 || sent == -6) pendingNavigation.Add(key);
                else pendingNavigation.Remove(key);
#if MEDIA_QA
                Program.Log($"Navigation listeners={sent}");
#endif
            }
        }

        public async Task<bool> PrepareActionAsync(string id)
        {
            var tab = curTab;
            if (tab == null || tab.IsInternal) return true;
            SyncExtensionTab();
            for (int i = 0; i < 12 && pendingNavigation.Contains((tab.Id, id)); i++)
            {
                NotifyNavigation(tab, true);
                await Task.Delay(75);
                if (curTab != tab || !tabMap.ContainsKey(tab.Id)) return false;
            }
            return true;
        }

        public ObservableCollection<TabItem> Tabs { get; } = new();
        public TabItem? ActiveTab => curTab;
        public long ProfileId => profId;
        public bool IsPrivate => isPriv;
        public bool OwnsTab(long id) => tabMap.ContainsKey(id);

        public event Action<TabItem?>? ActiveChanged;
        public event Action<bool>? FullChanged;
        public event Action? LastClosed;
        public event Action<string, string, string>? CredCaptured;

        public TabSvc(long profileId, EventBus bus, ThemeSvc theme, bool isPrivate = false)
        {
            isPriv = isPrivate;
            profId = isPrivate ? -1 : profileId;
            evtBus = bus;
            themeSvc = theme;
            sessPath = isPrivate ? string.Empty : Path.Combine(PortableEnv.DataDir, $"session_{profId}.json");
            http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd(ThemeSvc.DefUa);
            themeSvc.Changed += SyncTabVisuals;
        }

        private void SyncTabVisuals()
        {
            bool fav = themeSvc.Prefs.ShowFav;
            bool prv = themeSvc.Prefs.ShowTabPrev;
            bool mem = themeSvc.Prefs.ShowTabMem;
            bool grp = themeSvc.Prefs.TabGroupsOn;
            foreach (TabItem t in Tabs)
            {
                t.ShowFav = fav;
                t.ShowPrev = prv;
                t.ShowMem = mem;
                t.ShowGroup = grp;
                t.IsGroupHide = grp && !string.IsNullOrEmpty(t.GroupName) && hidGrps.Contains(t.GroupName) && t != curTab;
            }
            if (mem) RefreshTabMemory();
        }

        public void BindSurface(WebSurface surf)
        {
            surface = surf;
            surface.KeepBgAlive = themeSvc.Prefs.BgPlayOn;

            if (sleepTmr == null)
            {
                sleepTmr = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
                sleepTmr.Tick += OnSleepTick;
                sleepTmr.Start();
            }
            if (memTmr == null)
            {
                memTmr = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                memTmr.Tick += (_, _) => RefreshTabMemory();
                memTmr.Start();
                RefreshTabMemory();
            }
        }

        public void SyncPerfPrefs()
        {
            if (surface != null)
                surface.KeepBgAlive = themeSvc.Prefs.BgPlayOn;
        }

        public void BindWindow(IntPtr hwnd)
        {
            winHwnd = hwnd;
        }

        public TabItem NewTab(string? url = null, bool activate = true)
        {
            long id = nextId++;
            string defUrl = themeSvc.Prefs.NewTabMode == "home"
                ? themeSvc.Prefs.Homepage
                : "orionce://newtab";
            var item = new TabItem(id)
            {
                Url = string.IsNullOrWhiteSpace(url) ? defUrl : NormalizeUrl(url),
                Title = "Nueva pestaña",
                LastActive = DateTime.UtcNow,
                ShowFav = themeSvc.Prefs.ShowFav,
                ShowPrev = themeSvc.Prefs.ShowTabPrev,
                ShowMem = themeSvc.Prefs.ShowTabMem,
                ShowGroup = themeSvc.Prefs.TabGroupsOn
            };
            UpdateInternalTitle(item);

            if (themeSvc.Prefs.OpenNextToCur && curTab != null)
            {
                int curIdx = Tabs.IndexOf(curTab);
                if (curIdx >= 0 && curIdx + 1 <= Tabs.Count)
                    Tabs.Insert(curIdx + 1, item);
                else
                    Tabs.Add(item);
            }
            else
            {
                Tabs.Add(item);
            }
            tabMap[id] = item;

            // SelectTab creates the surface and initiates the first navigation.
            if (activate) SelectTab(item);

            return item;
        }

        private long lastPreview;
        public void RefreshPreview(TabItem tab)
        {
            if (tab != curTab || !themeSvc.Prefs.ShowTabPrev || tab.IsInternal || tab.Host == null ||
                surface?.VisibleHwnd != tab.Host.Hwnd || !surface.IsVisible || !Uri.TryCreate(tab.Url, UriKind.Absolute, out var url)
                || url.Scheme is not ("http" or "https") || url.Host == "accounts.google.com") return;
            if (tab.PreviewBmp != null && Environment.TickCount64 - lastPreview < 750) return;
            lastPreview = Environment.TickCount64;
            try
            {
                var image = PreviewCapture.Read(tab.Host.Hwnd);
                if (image != null) tab.PreviewBmp = image;
            }
            catch (Exception ex) { Diagnostics.Record(Incident.PreviewError, ex); }
        }

        public void SelectTab(TabItem? item)
        {
            if (item == null || curTab == item) return;
            if (curTab != null)
            {
                if (themeSvc.Prefs.ShowTabPrev && !curTab.IsInternal && curTab.Host != null)
                    RefreshPreview(curTab);
                curTab.IsSelected = false;
                curTab.LastActive = DateTime.UtcNow;
                prevTab = curTab;
            }

            curTab = item;
            curTab.IsSelected = true;
            curTab.IsGroupHide = false;
            curTab.LastActive = DateTime.UtcNow;

            if (curTab.IsInternal)
            {
                surface?.HideAll();
                if (surface != null)
                    surface.Visibility = System.Windows.Visibility.Collapsed;
            }
            else
            {
                if (surface != null)
                {
                    surface.Visibility = System.Windows.Visibility.Visible;
                    if (surface.HostHwnd == IntPtr.Zero)
                        surface.UpdateLayout();
                }

                bool wake = curTab.IsSleeping;
                curTab.IsSleeping = false;
                bool isNew = curTab.Host == null;
                EnsureHost(curTab, curTab.Url);
                if (curTab.Host != null && curTab.Host.Hwnd != IntPtr.Zero)
                {
                    surface?.Show(curTab.Host.Hwnd);
                    if (wake && curTab.Saved is { } saved)
                    {
                        using var lease = new PageLease(curTab.Host.Hwnd);
                        if (!lease.Restore(saved)) curTab.Host.LoadUrl(curTab.Url);
                        saved.Dispose();
                        curTab.Saved = null;
                    }
                    else if (isNew || wake) curTab.Host.LoadUrl(curTab.Url);
                }
            }

            SyncExtensionTab();
            ActiveChanged?.Invoke(curTab);
        }

        public void TogglePin(TabItem item)
        {
            item.IsPinned = !item.IsPinned;
            int oldIdx = Tabs.IndexOf(item);
            if (oldIdx < 0) return;

            int pinCnt = 0;
            foreach (TabItem t in Tabs)
            {
                if (t != item && t.IsPinned) pinCnt++;
            }
            int dstIdx = item.IsPinned ? pinCnt : pinCnt;
            if (oldIdx != dstIdx && dstIdx >= 0 && dstIdx < Tabs.Count)
                Tabs.Move(oldIdx, dstIdx);
        }

        public void SetTabGroup(TabItem item, string name, string colorHex)
        {
            string clean = (name ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(clean)) return;
            item.GroupName = clean;
            item.GroupColor = colorHex;
            item.ShowGroup = themeSvc.Prefs.TabGroupsOn;
            item.IsGroupHide = false;
        }

        public void RemoveFromGroup(TabItem item)
        {
            item.GroupName = string.Empty;
            item.IsGroupHide = false;
        }

        public void ToggleGroupCollapse(string groupName)
        {
            if (string.IsNullOrEmpty(groupName)) return;
            if (!hidGrps.Add(groupName))
                _ = hidGrps.Remove(groupName);
            SyncTabVisuals();
        }

        public List<(string Name, string Color)> GetGroups()
        {
            var res = new List<(string Name, string Color)>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (TabItem t in Tabs)
            {
                if (!string.IsNullOrEmpty(t.GroupName) && seen.Add(t.GroupName))
                    res.Add((t.GroupName, t.GroupColor));
            }
            return res;
        }

        private bool sampling;
        private bool disposed;

        public async void RefreshTabMemory()
        {
            if (sampling || disposed || !themeSvc.Prefs.ShowTabMem) return;
            sampling = true;
            try
            {
                // SNAPSHOT NATIVE PAGE IDS ON THE OWNER THREAD.
                var pages = Tabs.Select(tab =>
                {
                    using var lease = tab.Host == null ? null : new PageLease(tab.Host.Hwnd);
                    return (tab, host: tab.Host, pid: lease?.Pid ?? 0);
                }).ToArray();
                var memory = await Task.Run(SessionMemory.Read);
                if (disposed || !themeSvc.Prefs.ShowTabMem) return;
                string total = memory.Complete ? $"{memory.Total / 1048576.0:F1} MiB" : "medici?n incompleta";
                foreach (var (tab, host, pid) in pages)
                {
                    if (host != tab.Host || !tabMap.ContainsKey(tab.Id)) continue;
                    long? bytes = memory.ForPage(pid);
                    tab.MemText = tab.IsSleeping ? "Suspendida" : tab.IsInternal ? "Interfaz" :
                        bytes.HasValue ? $"{bytes.Value / 1048576.0:F1} MiB" : "Sin datos";
                    tab.MemDetail = $"RAM privada de la sesi?n: {total}" +
                        (pid > 0 ? $"\nProceso web {pid} (puede ser compartido)" : "");
                }
            }
            finally { sampling = false; }
        }

        public void CloseTab(TabItem item)
        {
            if (item.IsPinned && themeSvc.Prefs.ProtectPin && Tabs.Count > 1) return;

            int idx = Tabs.IndexOf(item);
            if (idx < 0) return;

            if (!string.IsNullOrWhiteSpace(item.Url) && !string.Equals(item.Url, "orionce://newtab", StringComparison.OrdinalIgnoreCase))
                closedUrls.Push(item.Url);

            bool wasSel = curTab == item;
            // DO NOT RETAIN A CLOSED VIEW AS THE PREVIOUS SELECTION.
            if (wasSel) curTab = null;
            item.IsSelected = false;
            item.PreviewBmp = null;
            _ = Tabs.Remove(item);
            _ = tabMap.Remove(item.Id);
            pendingNavigation.RemoveWhere(key => key.Tab == item.Id);
            if (extensionTabs.Remove(item.Id, out var entry)) NativeApi.DeleteTabs(new[] { entry.Id }, 1);
            if (prevTab == item) prevTab = null;

            item.Saved?.Dispose();
            item.Saved = null;
            if (item.Host != null)
            {
                surface?.Detach(item.Host.Hwnd);
                item.Host.Dispose();
                item.Host = null;
            }

            if (Tabs.Count == 0)
            {
                if (themeSvc.Prefs.CloseWinLast)
                {
                    LastClosed?.Invoke();
                    return;
                }
                _ = NewTab("orionce://newtab", true);
                return;
            }

            if (wasSel)
            {
                if (themeSvc.Prefs.RetLastTab && prevTab != null && Tabs.Contains(prevTab))
                {
                    SelectTab(prevTab);
                    return;
                }
                int nextIdx = Math.Clamp(idx, 0, Tabs.Count - 1);
                SelectTab(Tabs[nextIdx]);
            }
        }

        public bool ReopenClosed()
        {
            while (closedUrls.Count > 0)
            {
                string url = closedUrls.Pop();
                if (!string.IsNullOrWhiteSpace(url))
                {
                    _ = NewTab(url, true);
                    return true;
                }
            }
            return false;
        }

        public void SaveSession()
        {
            if (isPriv || string.IsNullOrEmpty(sessPath)) return;
            try
            {
                var urls = new List<string>(Tabs.Count);
                foreach (TabItem t in Tabs)
                {
                    if (!string.IsNullOrWhiteSpace(t.Url))
                        urls.Add(t.Url);
                }
                File.WriteAllText(sessPath, JsonSerializer.Serialize(urls));
            }
            catch
            {
                // IGNORE SESSION PERSISTENCE IO ERRORS
            }
        }

        public List<string> LoadLastSession()
        {
            if (isPriv || string.IsNullOrEmpty(sessPath)) return new List<string>();
            try
            {
                if (!File.Exists(sessPath)) return new List<string>();
                string json = File.ReadAllText(sessPath);
                return JsonSerializer.Deserialize<List<string>>(json) ?? new List<string>();
            }
            catch
            {
                return new List<string>();
            }
        }

        public void Navigate(string raw)
        {
            if (curTab == null) return;
            string target = StripUrlTrackers(NormalizeUrl(raw));
            curTab.PreviewBmp = null;
            curTab.Url = target;
            curTab.IsSleeping = false;
            curTab.LastActive = DateTime.UtcNow;
            UpdateInternalTitle(curTab);

            if (curTab.IsInternal)
            {
                curTab.IsLoading = false;
                curTab.Progress = 0;
                curTab.IconUrl = string.Empty;
                curTab.Favicon = null;
                surface?.HideAll();
                if (surface != null)
                    surface.Visibility = System.Windows.Visibility.Collapsed;
                SyncExtensionTab();
                ActiveChanged?.Invoke(curTab);
                return;
            }

            // UNHIDE SURFACE AND MEASURE BEFORE CREATING NATIVE HWND ON FIRST NAVIGATION
            SyncExtensionTab();
            ActiveChanged?.Invoke(curTab);
            if (surface != null)
            {
                surface.Visibility = System.Windows.Visibility.Visible;
                if (surface.HostHwnd == IntPtr.Zero)
                    surface.UpdateLayout();
            }

            bool isNew = curTab.Host == null;
            EnsureHost(curTab, target);
            if (curTab.Host != null)
            {
                surface?.Show(curTab.Host.Hwnd);
                Program.Log($"NAVIGATE -> 0x{curTab.Host.Hwnd:X} (NEW={isNew})");
                curTab.Host.LoadUrl(target);
            }
            SyncExtensionTab();
            ActiveChanged?.Invoke(curTab);
        }

        public void OpenOrFocusInternal(string url)
        {
            foreach (TabItem t in Tabs)
            {
                if (string.Equals(t.Url, url, StringComparison.OrdinalIgnoreCase))
                {
                    SelectTab(t);
                    return;
                }
            }
            _ = NewTab(url, true);
        }

        public void ReconfigureAllExtensions()
        {
            // REAPPLY INSTALLED EXTENSION SCRIPTS TO ALL LIVE WEBVIEWS
            foreach (TabItem t in Tabs)
            {
                if (t.Host != null && t.Host.Hwnd != IntPtr.Zero)
                {
                    NativeApi.ConfigureWebViewExtensions(t.Host.Hwnd, profId);
                    SyncExtensionTab(t);
                }
            }
        }

        private void OnSleepTick(object? sender, EventArgs e)
        {
            int mins = themeSvc.Prefs.SleepMins;
            if (mins <= 0) return;

            foreach (TabItem tab in Tabs)
                if (!tab.Checking && Eligible(tab, mins))
                    TrySleep(tab, tab.Host!, tab.LastActive);
        }

        private bool Eligible(TabItem tab, int mins) =>
            !disposed && mins > 0 && tab != curTab && !tab.IsInternal &&
            !tab.IsLoading && tab.Host is { IsLoading: false } &&
            (DateTime.UtcNow - tab.LastActive).TotalMinutes >= mins &&
            Uri.TryCreate(tab.Url, UriKind.Absolute, out var url) &&
            url.Scheme is "http" or "https" && url.UserInfo.Length == 0;

        private async void TrySleep(TabItem tab, WebViewHost host, DateTime stamp)
        {
            tab.Checking = true;
            try
            {
                string url = tab.Url;
                using var lease = new PageLease(host.Hwnd);
                int pid = lease.Pid;
                if (pid <= 0 || !await lease.CanSleepAsync() || host != tab.Host ||
                    tab.LastActive != stamp || tab.Url != url || !Eligible(tab, themeSvc.Prefs.SleepMins) ||
                    lease.Pid != pid || !tabMap.ContainsKey(tab.Id)) return;
                var saved = lease.SaveSession();
                if (saved == null) return;
                tab.Saved = saved;
                tab.IsSleeping = true;
                tab.Host = null;
                tab.PreviewBmp = null;
                surface?.Detach(host.Hwnd);
                host.Dispose();
            }
            finally { tab.Checking = false; }
        }

        public void HandleEvent(UiEvt evt, Dispatcher disp)
        {
            if (!tabMap.TryGetValue(evt.TabId, out TabItem? tab) || tab.IsSleeping) return;

            switch (evt.Kind)
            {
                case UiEvtKind.Progress:
                    tab.Progress = evt.Num;
                    break;
                case UiEvtKind.Loading:
                    tab.IsLoading = evt.Flag;
                    if (!evt.Flag)
                    {
                        tab.Progress = 0;
                        NotifyNavigation(tab);
                        _ = disp.InvokeAsync(() =>
                        {
                            try
                            {
                                if (!Uri.TryCreate(tab.Url, UriKind.Absolute, out var page)
                                    || page.Scheme is not ("http" or "https")
                                    || page.IdnHost == "accounts.google.com") return;
                                InjectShieldIfEnabled(tab);
                                FormatJsonIfEnabled(tab);
                                AutofillPwdIfEnabled(tab);
                            }
                            catch
                            {
                                // IGNORE POST-LOAD SCRIPT INJECTION ERRORS
                            }
                        }, DispatcherPriority.ApplicationIdle);
                    }
                    break;
                case UiEvtKind.Snapshot:
                    DecodeSnapshot(tab, evt.Data, disp);
                    return;
                case UiEvtKind.FormSubmit:
                    HandleFormSubmit(tab, evt.Text);
                    break;
                case UiEvtKind.Url:
                    if (!tab.IsInternal && !string.IsNullOrEmpty(evt.Text))
                    {
                        if (tab.Url != evt.Text) tab.PreviewBmp = null;
                        tab.Url = evt.Text;
                    }
                    break;
                case UiEvtKind.Title:
                    if (!tab.IsInternal && !string.IsNullOrEmpty(evt.Text))
                    {
                        if (tab.Title == evt.Text) return;
                        tab.Title = evt.Text;
                        if (!isPriv && !themeSvc.Prefs.DisableHist && tab.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                            NativeApi.AddHistoryEntry(profId, tab.Url, evt.Text);
                    }
                    break;
                case UiEvtKind.NavState:
                    tab.CanBack = evt.Flag;
                    tab.CanForward = evt.Flag2;
                    break;
                case UiEvtKind.Favicon:
                    LoadCrispIcon(tab, evt.Extra, disp);
                    return;
                case UiEvtKind.Fullscreen:
                    if (tab == curTab)
                        FullChanged?.Invoke(evt.Flag);
                    break;
                case UiEvtKind.CloseReq:
                    CloseTab(tab);
                    break;
            }

            if (evt.Kind is UiEvtKind.Url or UiEvtKind.Title)
            {
                SyncExtensionTab(tab);
                if (evt.Kind == UiEvtKind.Url && !tab.IsLoading) NotifyNavigation(tab);
            }
            if (tab == curTab)
                ActiveChanged?.Invoke(tab);
        }

        public string NormalizeUrl(string raw)
        {
            string txt = (raw ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(txt)) return "orionce://newtab";
            if (txt.StartsWith("orionce://", StringComparison.OrdinalIgnoreCase)) return txt.ToLowerInvariant();
            if (txt.Contains('@') && (!Uri.TryCreate(txt.Contains("://") ? txt : "https://" + txt,
                UriKind.Absolute, out var addr) || addr.UserInfo.Length != 0)) return "orionce://newtab";
            if (txt.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || txt.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || txt.StartsWith("moz-extension://", StringComparison.OrdinalIgnoreCase)
                || txt.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase)
                || txt.StartsWith("about:", StringComparison.OrdinalIgnoreCase)
                || txt.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
                return txt;

            if (!txt.Contains(' ') && txt.Contains('.'))
                return "https://" + txt;

            // DO NOT SEND CREDENTIALS OR MALFORMED URLS TO SEARCH.
            string decoded = Uri.UnescapeDataString(txt);
            if (decoded.Contains('@') || decoded.Contains("://") || decoded.StartsWith("//") ||
                decoded.StartsWith("http:", StringComparison.OrdinalIgnoreCase) ||
                decoded.StartsWith("https:", StringComparison.OrdinalIgnoreCase)) return "orionce://newtab";
            SearchOpt eng = SearchOpt.Find(themeSvc.Prefs.SearchId);
            return eng.BuildUrl(txt);
        }

        public string StripUrlTrackers(string url)
        {
            int mode = themeSvc.Prefs.StripTrack;
            if (mode <= 0 || string.IsNullOrWhiteSpace(url)) return url;
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)) return url;
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return url;
            if (string.IsNullOrEmpty(uri.Query)) return url;

            var trk = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "utm_source", "utm_medium", "utm_campaign", "utm_term", "utm_content",
                "fbclid", "gclid", "yclid", "mc_cid", "mc_eid", "igshid", "_hsenc", "_hsmi", "si"
            };
            if (mode >= 2)
            {
                _ = trk.Add("ref");
                _ = trk.Add("ref_src");
                _ = trk.Add("trk");
                _ = trk.Add("spm");
            }

            string[] parts = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries);
            var kept = new List<string>(parts.Length);
            bool chg = false;
            foreach (string p in parts)
            {
                int eq = p.IndexOf('=');
                string key = eq >= 0 ? Uri.UnescapeDataString(p[..eq]) : Uri.UnescapeDataString(p);
                if (trk.Contains(key))
                    chg = true;
                else
                    kept.Add(p);
            }
            if (!chg) return url;

            var bld = new UriBuilder(uri) { Query = string.Join("&", kept) };
            return bld.Uri.AbsoluteUri;
        }

        private void InjectShieldIfEnabled(TabItem tab)
        {
            if (tab.IsInternal || !themeSvc.Prefs.ShieldOn || tab.Host == null || tab.Host.Hwnd == IntPtr.Zero) return;
            string js = "(function(){try{"
                + "if(window.__orionShield)return;window.__orionShield=true;"
                + "var st=document.getElementById('orionce-shield-css');"
                + "if(!st){st=document.createElement('style');st.id='orionce-shield-css';"
                + "st.textContent='ins.adsbygoogle,[id^=\"google_ads\"],iframe[src*=\"doubleclick\"],iframe[src*=\"googlesyndication\"],.ad-banner,.popunder{display:none!important}';"
                + "(document.head||document.documentElement).appendChild(st);}"
                + "var bad=/doubleclick|googlesyndication|googleadservices|popads|popcash|propellerads|adsterra|exoclick|clickadu|hilltopads|admaven|onclkds|alwingulla|bescornsummas|s8ey\\.com|w1fky\\.com|m1rs\\.com|afu\\.php|\\.cyou\\//i;"
                + "var orig=window.open;"
                + "window.open=function(u){try{if(!u||bad.test(String(u)))return null;}catch(e){}return orig?orig.apply(this,arguments):null;};"
                + "}catch(e){}})();";
            NativeApi.InjectScript(tab.Host.Hwnd, js);
        }

        private static void DecodeSnapshot(TabItem tab, byte[]? raw, Dispatcher disp)
        {
            if (raw == null || raw.Length == 0 || tab.Host == null) return;
            var host = tab.Host;
            _ = Task.Run(() =>
            {
                try
                {
                    using var ms = new MemoryStream(raw);
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.DecodePixelWidth = 260;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    bmp.Freeze();
                    _ = disp.InvokeAsync(() =>
                    {
                        if (tab.Host == host) tab.PreviewBmp = bmp;
                    }, DispatcherPriority.Background);
                }
                catch
                {
                    // IGNORE CORRUPT OR TRANSIENT SNAPSHOT BYTES
                }
            });
        }

        private void FormatJsonIfEnabled(TabItem tab)
        {
            if (tab.IsInternal || !themeSvc.Prefs.FormatJson || tab.Host == null || tab.Host.Hwnd == IntPtr.Zero) return;
            bool dark = themeSvc.ResolveDark();
            string bg = dark ? "#111318" : "#F5F7FA";
            string card = dark ? "#1E222B" : "#FFFFFF";
            string fg = dark ? "#ECEEF2" : "#181C24";
            string bdr = dark ? "#2C303A" : "#D8DEE8";
            string js = "(function(){if(window.__oJson)return;var ct=(document.contentType||'').toLowerCase();"
                + "var b=document.body;var pre=b&&b.children.length===1&&b.firstElementChild.tagName==='PRE'?b.firstElementChild:null;"
                + "if(ct.indexOf('json')<0&&!pre)return;var raw=(pre?pre.textContent:b?b.innerText:'').trim();"
                + "if(!raw||(raw[0]!=='{'&&raw[0]!=='['))return;try{var o=JSON.parse(raw);window.__oJson=1;"
                + $"b.style.cssText='margin:0;padding:24px;background:{bg};color:{fg};font-family:Consolas,monospace;font-size:13px;line-height:1.5;';"
                + "b.innerHTML='';var p=document.createElement('pre');"
                + $"p.style.cssText='margin:0;white-space:pre-wrap;word-break:break-word;background:{card};padding:20px;border-radius:12px;border:1px solid {bdr};';"
                + "p.textContent=JSON.stringify(o,null,2);b.appendChild(p);}catch(e){}})();";
            NativeApi.InjectScript(tab.Host.Hwnd, js);
        }

        private void AutofillPwdIfEnabled(TabItem tab)
        {
            if (isPriv || tab.IsInternal || !themeSvc.Prefs.OfferFillPwd || tab.Host == null || tab.Host.Hwnd == IntPtr.Zero) return;
            if (!Uri.TryCreate(tab.Url, UriKind.Absolute, out Uri? uri) || string.IsNullOrEmpty(uri.Host)) return;
            // RESTRICT AUTOFILL STRICTLY TO HTTPS AND EXACT ORIGIN (HOST + PORT)
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return;

            List<(long Id, string Url, string User, string Pass)> list = NativeApi.ReadPasswords(profId, uri.Host);
            string usr = string.Empty;
            string pwd = string.Empty;
            foreach (var itm in list)
            {
                if (Uri.TryCreate(itm.Url, UriKind.Absolute, out Uri? eUri)
                    && eUri.Scheme == Uri.UriSchemeHttps
                    && string.Equals(eUri.IdnHost, uri.IdnHost, StringComparison.OrdinalIgnoreCase)
                    && eUri.Port == uri.Port)
                {
                    usr = itm.User;
                    pwd = itm.Pass;
                    break;
                }
            }
            if (string.IsNullOrEmpty(usr) || string.IsNullOrEmpty(pwd)) return;

            string uEsc = JsonSerializer.Serialize(usr);
            string pEsc = JsonSerializer.Serialize(pwd);
            string origin = JsonSerializer.Serialize(uri.GetLeftPart(UriPartial.Authority));
            string js = "if (location.origin === " + origin + ") (function(u,p){var pw=document.querySelector('input[type=\"password\"]');if(!pw||pw.value)return;"
                + "var us=document.querySelector('input[type=\"email\"],input[type=\"text\"][name*=\"user\"],input[type=\"text\"][name*=\"mail\"],input[autocomplete=\"username\"]');"
                + "if(us&&!us.value){us.value=u;us.dispatchEvent(new Event('input',{bubbles:true}));}"
                + $"pw.value=p;pw.dispatchEvent(new Event('input',{{bubbles:true}}));}})({uEsc},{pEsc});";
            NativeApi.InjectScript(tab.Host.Hwnd, js);
        }

        private void HandleFormSubmit(TabItem tab, string json)
        {
            if (isPriv || !themeSvc.Prefs.OfferSavePwd || string.IsNullOrWhiteSpace(json) || tab.IsInternal) return;
            try
            {
                using JsonDocument doc = JsonDocument.Parse(json);
                string user = doc.RootElement.TryGetProperty("username", out JsonElement uEl) ? (uEl.GetString() ?? string.Empty) : string.Empty;
                string pass = doc.RootElement.TryGetProperty("password", out JsonElement pEl) ? (pEl.GetString() ?? string.Empty) : string.Empty;
                if (!string.IsNullOrWhiteSpace(user) && !string.IsNullOrWhiteSpace(pass))
                    CredCaptured?.Invoke(tab.Url, user, pass);
            }
            catch
            {
                // IGNORE MALFORMED CREDENTIAL PAYLOAD
            }
        }

        private void EnsureHost(TabItem tab, string? initUrl)
        {
            if (tab.Host != null || surface == null) return;
            IntPtr parent = surface.HostHwnd != IntPtr.Zero ? surface.HostHwnd : winHwnd;
            if (parent == IntPtr.Zero)
            {
                Program.Log("ENSUREHOST SKIPPED: NO PARENT HWND");
                return;
            }

            tab.Host = new WebViewHost(tab.Id, parent, profId, evtBus, initUrl);
            SyncExtensionTab(tab);
            surface.Attach(tab.Host.Hwnd);
            Program.Log($"WEBVIEW CREATED: 0x{tab.Host.Hwnd:X}");
        }

        private static void UpdateInternalTitle(TabItem tab)
        {
            if (!tab.IsInternal) return;
            tab.Title = tab.Url switch
            {
                "orionce://settings" => "Configuración",
                "orionce://extensions" => "Extensiones",
                "orionce://downloads" => "Descargas",
                "orionce://history" => "Historial",
                "orionce://bookmarks" => "Marcadores",
                _ => "Nueva pestaña"
            };
        }

        public event Action<string, BitmapSource>? IconReady;

        private void LoadCrispIcon(TabItem tab, string iconUrls, Dispatcher disp)
        {
            if (string.IsNullOrWhiteSpace(iconUrls)) return;
            string first = iconUrls.Split('\n', StringSplitOptions.RemoveEmptyEntries)[0].Trim();
            if (string.IsNullOrEmpty(first) || first == tab.IconUrl) return;
            tab.IconUrl = first;

            _ = Task.Run(async () =>
            {
                try
                {
                    byte[] bytes = await http.GetByteArrayAsync(first);
                    if (bytes.Length == 0) return;
                    using var ms = new MemoryStream(bytes);
                    var decoder = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    BitmapFrame best = decoder.Frames[0];
                    foreach (var frame in decoder.Frames)
                    {
                        if (frame.PixelWidth > best.PixelWidth ||
                            (frame.PixelWidth == best.PixelWidth && frame.Format.BitsPerPixel > best.Format.BitsPerPixel))
                            best = frame;
                    }
                    best.Freeze();
                    _ = disp.InvokeAsync(() =>
                    {
                        if (tab.IconUrl != first) return;
                        tab.Favicon = best;
                        if (!isPriv && Uri.TryCreate(tab.Url, UriKind.Absolute, out var page) && page.Scheme is "http" or "https")
                            IconReady?.Invoke(page.GetLeftPart(UriPartial.Authority), best);
                    }, DispatcherPriority.Background);
                }
                catch
                {
                    // KEEP FALLBACK ICON ON NETWORK OR FORMAT FAILURE
                }
            });
        }

        public void Dispose()
        {
            disposed = true;
            themeSvc.Changed -= SyncTabVisuals;
            sleepTmr?.Stop();
            memTmr?.Stop();
            foreach (TabItem t in Tabs)
            {
                t.Saved?.Dispose();
                t.Saved = null;
                t.Host?.Dispose();
                t.Host = null;
            }
            if (extensionWindow != 0)
            {
                NativeApi.CloseOrionWindowEntry(extensionWindow);
                extensionWindow = 0;
                extensionTabs.Clear();
            }
            curTab = prevTab = null;
            closedUrls.Clear();
            Tabs.Clear();
            tabMap.Clear();
            http.Dispose();
        }
    }
}

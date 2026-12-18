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
                    ApplySiteUserAgent(curTab, curTab.Url);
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
            _ = tabUa.Remove(item.Id);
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

        private readonly Dictionary<long, string> tabUa = new();

        private void ApplySiteUserAgent(TabItem tab, string? url)
        {
            if (tab.IsInternal || tab.Host == null || tab.Host.Hwnd == IntPtr.Zero) return;
            if (!string.IsNullOrWhiteSpace(themeSvc.Prefs.CustomUa)) return;

            string desired = string.Empty;
            if (!string.IsNullOrWhiteSpace(url) && Uri.TryCreate(url, UriKind.Absolute, out Uri? u))
            {
                string host = u.IdnHost.ToLowerInvariant();
                if (host == "web.whatsapp.com" || host.EndsWith(".whatsapp.com", StringComparison.Ordinal))
                    desired = ThemeSvc.DefUa;
            }

            if (tabUa.TryGetValue(tab.Id, out string? current) && current == desired)
                return;
            tabUa[tab.Id] = desired;
            NativeApi.SetCustomUserAgent(tab.Host.Hwnd, desired);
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
                ApplySiteUserAgent(curTab, target);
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

        [System.Runtime.InteropServices.DllImport("psapi.dll", SetLastError = true)]
        private static extern bool EmptyWorkingSet(IntPtr hProcess);

        private void TrimBackgroundTabs()
        {
            int activePid = 0;
            if (curTab?.Host != null && curTab.Host.Hwnd != IntPtr.Zero)
            {
                using var activeLease = new PageLease(curTab.Host.Hwnd);
                activePid = activeLease.Pid;
            }

            var seen = new HashSet<int>();
            foreach (TabItem tab in Tabs)
            {
                if (tab == curTab || tab.IsInternal || tab.IsSleeping || tab.Host == null || tab.Host.Hwnd == IntPtr.Zero)
                    continue;
                if ((DateTime.UtcNow - tab.LastActive).TotalSeconds < 90)
                    continue;
                using var lease = new PageLease(tab.Host.Hwnd);
                int pid = lease.Pid;
                if (pid <= 0 || pid == activePid || !seen.Add(pid)) continue;
                try
                {
                    using var proc = System.Diagnostics.Process.GetProcessById(pid);
                    _ = EmptyWorkingSet(proc.Handle);
                }
                catch
                {
                    // IGNORE EXITED OR PROTECTED CHILD PROCESSES
                }
            }
        }

        private void OnSleepTick(object? sender, EventArgs e)
        {
            TrimBackgroundTabs();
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
                                    || page.Scheme is not ("http" or "https")) return;
                                InjectForceDarkIfEnabled(tab);
                                InjectMediaFloat(tab);
                                InjectGmailBannerFix(tab);
                                if (page.IdnHost == "accounts.google.com") return;
                                InjectPwdEye(tab);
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
                        ApplySiteUserAgent(tab, evt.Text);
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
                + "st.textContent='input:focus:not(:focus-visible),textarea:focus:not(:focus-visible),[contenteditable]:focus:not(:focus-visible){outline:none!important;}ins.adsbygoogle,[id^=\"google_ads\"],iframe[src*=\"doubleclick\"],iframe[src*=\"googlesyndication\"],.ad-banner,.popunder,ytd-ad-slot-renderer,ytd-banner-promo-renderer,ytd-display-ad-renderer,ytd-promoted-sparkles-web-renderer,#masthead-ad,#player-ads,.ytp-ad-overlay-container{display:none!important}';"
                + "(document.head||document.documentElement).appendChild(st);}"
                + "var bad=/doubleclick|googlesyndication|googleadservices|popads|popcash|propellerads|adsterra|exoclick|clickadu|hilltopads|admaven|onclkds|alwingulla|bescornsummas|s8ey\\.com|w1fky\\.com|m1rs\\.com|afu\\.php|\\.cyou\\//i;"
                + "var orig=window.open;"
                + "window.open=function(u){try{if(!u||bad.test(String(u)))return null;}catch(e){}return orig?orig.apply(this,arguments):null;};"
                + "try{window.canRunAds=true;window.adblock=false;window.isAdBlockActive=false;window.adBlockDetected=function(){};}catch(e){}"
                + "var defuseAnti=function(){try{var re=/using extensions to block ads|disable your ad ?blocker|disabling these ads blocker|ad ?blocker detected/i;"
                + "document.querySelectorAll('div,section,aside').forEach(function(el){if(el.children.length>8)return;var cs=getComputedStyle(el);"
                + "if((cs.position==='fixed'||cs.position==='absolute')&&re.test(el.textContent||'')){el.remove();document.body.style.overflow='auto';document.documentElement.style.overflow='auto';}});"
                + "}catch(e){}};setTimeout(defuseAnti,800);setTimeout(defuseAnti,2500);"
                + "if(/(^|\\.)youtube\\.com$/i.test(location.hostname)){"
                + "var skipAds=function(){try{"
                + "var btn=document.querySelector('.ytp-skip-ad-button,.ytp-ad-skip-button-modern,.ytp-ad-skip-button');"
                + "if(btn)btn.click();"
                + "var ad=document.querySelector('.html5-video-player.ad-showing');"
                + "if(ad){var v=ad.querySelector('video');if(v){v.muted=true;if(isFinite(v.duration)&&v.duration>0&&v.currentTime<v.duration-0.1)v.currentTime=v.duration;}}"
                + "}catch(e){}};"
                + "skipAds();setInterval(skipAds,800);"
                + "if(window.MutationObserver){var adT=0;new MutationObserver(function(){if(adT)return;adT=setTimeout(function(){adT=0;skipAds();},250);}).observe(document.documentElement,{childList:true,subtree:true});}"
                + "}"
                + "}catch(e){}})();";
            NativeApi.InjectScript(tab.Host.Hwnd, js);
        }

        private void InjectPwdEye(TabItem tab)
        {
            if (tab.IsInternal || tab.Host == null || tab.Host.Hwnd == IntPtr.Zero) return;
            if (Uri.TryCreate(tab.Url, UriKind.Absolute, out Uri? u) && string.Equals(u.IdnHost, "accounts.google.com", StringComparison.OrdinalIgnoreCase))
                return;
            // USE INLINE MATERIAL SYMBOLS SVG (NO EMOJI) AND SKIP INPUTS INSIDE SITES WITH OWN REVEAL
            string svgEye = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"18\" height=\"18\" viewBox=\"0 0 24 24\" fill=\"currentColor\"><path d=\"M12 4.5C7 4.5 2.73 7.61 1 12c1.73 4.39 6 7.5 11 7.5s9.27-3.11 11-7.5c-1.73-4.39-6-7.5-11-7.5zM12 17c-2.76 0-5-2.24-5-5s2.24-5 5-5 5 2.24 5 5-2.24 5-5 5zm0-8c-1.66 0-3 1.34-3 3s1.34 3 3 3 3-1.34 3-3-1.34-3-3-3z\"/></svg>";
            string svgOff = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"18\" height=\"18\" viewBox=\"0 0 24 24\" fill=\"currentColor\"><path d=\"M12 7c2.76 0 5 2.24 5 5 0 .65-.13 1.26-.36 1.83l2.92 2.92c1.51-1.26 2.7-2.89 3.43-4.75-1.73-4.39-6-7.5-11-7.5-1.4 0-2.74.25-3.98.7l2.16 2.16C10.74 7.13 11.35 7 12 7zM2 4.27l2.28 2.28.46.46A11.8 11.8 0 0 0 1 12c1.73 4.39 6 7.5 11 7.5 1.55 0 3.03-.3 4.38-.84l.42.42L19.73 22 21 20.73 3.27 3 2 4.27zM7.53 9.8l1.55 1.55c-.05.21-.08.43-.08.65 0 1.66 1.34 3 3 3 .22 0 .44-.03.65-.08l1.55 1.55c-.67.33-1.41.53-2.2.53-2.76 0-5-2.24-5-5 0-.79.2-1.53.53-2.2zm4.31-.78 3.15 3.15.02-.16c0-1.66-1.34-3-3-3l-.17.01z\"/></svg>";
            string js = "(function(){try{"
                + "if(window.__orionPwdEye)return;window.__orionPwdEye=true;"
                + "var eOn='" + svgEye.Replace("'", "\\'") + "';"
                + "var eOff='" + svgOff.Replace("'", "\\'") + "';"
                + "var add=function(){document.querySelectorAll('input[type=\"password\"]').forEach(function(inp){"
                + "if(inp.dataset.orionEye)return;inp.dataset.orionEye='1';"
                + "var p=inp.parentElement;if(!p)return;"
                + "if(p.querySelector('button[aria-label*=\"contrase\"],button[aria-label*=\"password\"],button[aria-label*=\"Show\"],button[aria-label*=\"Mostrar\"]'))return;"
                + "if(getComputedStyle(p).position==='static')p.style.position='relative';"
                + "var b=document.createElement('button');b.type='button';b.innerHTML=eOn;"
                + "b.title='Mostrar u ocultar contraseña';"
                + "b.style.cssText='position:absolute;right:8px;top:50%;transform:translateY(-50%);border:0;background:transparent;color:inherit;display:inline-flex;align-items:center;justify-content:center;width:28px;height:28px;border-radius:14px;cursor:pointer;opacity:0.7;z-index:9999;padding:0;';"
                + "b.onmouseenter=function(){b.style.opacity='1';};b.onmouseleave=function(){b.style.opacity='0.7';};"
                + "b.onclick=function(ev){ev.preventDefault();ev.stopPropagation();var show=inp.type==='password';inp.type=show?'text':'password';b.innerHTML=show?eOff:eOn;};"
                + "p.appendChild(b);"
                + "});};"
                + "add();if(window.MutationObserver){var pT=0;new MutationObserver(function(){if(pT)return;pT=setTimeout(function(){pT=0;add();},300);}).observe(document.documentElement,{childList:true,subtree:true});}"
                + "}catch(e){}})();";
            NativeApi.InjectScript(tab.Host.Hwnd, js);
        }

        private void InjectForceDarkIfEnabled(TabItem tab)
        {
            if (tab.IsInternal || !themeSvc.Prefs.ForceDarkWeb || !themeSvc.Prefs.IsDark || tab.Host == null || tab.Host.Hwnd == IntPtr.Zero) return;
            string js = "(function(){try{"
                + "if(document.getElementById('orionce-force-dark'))return;"
                + "var nodes=[document.body,document.documentElement];var decided=false;"
                + "for(var i=0;i<nodes.length;i++){if(!nodes[i])continue;var bg=getComputedStyle(nodes[i]).backgroundColor||'';"
                + "var m=bg.match(/rgba?\\((\\d+),\\s*(\\d+),\\s*(\\d+)(?:,\\s*([\\d.]+))?\\)/);"
                + "if(m){var a=m[4]!==undefined?parseFloat(m[4]):1;if(a>0.1){var lum=(0.2126*m[1]+0.7152*m[2]+0.0722*m[3])/255;if(lum<0.55)return;decided=true;break;}}}"
                + "var cs=getComputedStyle(document.documentElement).colorScheme||'';"
                + "if(!decided&&cs.indexOf('dark')!==-1)return;"
                + "var st=document.createElement('style');st.id='orionce-force-dark';"
                + "st.textContent='html{filter:invert(0.92) hue-rotate(180deg)!important;background:#111318!important;}img,video,picture,canvas,svg,iframe,[style*=\"background-image\"]{filter:invert(1) hue-rotate(180deg)!important;}';"
                + "(document.head||document.documentElement).appendChild(st);"
                + "}catch(e){}})();";
            NativeApi.InjectScript(tab.Host.Hwnd, js);
        }

        private void InjectGmailBannerFix(TabItem tab)
        {
            if (tab.IsInternal || tab.Host == null || tab.Host.Hwnd == IntPtr.Zero) return;
            if (!Uri.TryCreate(tab.Url, UriKind.Absolute, out Uri? u)) return;
            string host = u.IdnHost.ToLowerInvariant();
            bool isGmail = host == "mail.google.com";
            bool isOutlook = host == "outlook.live.com" || host == "outlook.office.com" || host == "outlook.office365.com";
            if (!isGmail && !isOutlook) return;

            if (isGmail)
            {
                // HIDE GMAIL LEGACY BANNER AND PROMOTIONS SPONSORED ROWS WITHOUT SPOOFING UA
                string js = "(function(){try{"
                    + "if(window.__orionMailFix)return;window.__orionMailFix=true;"
                    + "var run=function(){"
                    + "document.querySelectorAll('div[role=\"alert\"],div[role=\"banner\"],.nH .vh,.b8.UC').forEach(function(el){"
                    + "var t=(el.textContent||'').toLowerCase();"
                    + "if(t.indexOf('no se admite esta versi')!==-1||t.indexOf('no longer supported')!==-1||t.indexOf('actualiza a un navegador admitido')!==-1){el.style.display='none';}});"
                    + "if(" + (themeSvc.Prefs.ShieldOn ? "true" : "false") + "){"
                    + "document.querySelectorAll('tr.zA').forEach(function(tr){"
                    + "if(tr.dataset.orionAdHid)return;"
                    + "var badges=tr.querySelectorAll('span,div');"
                    + "for(var i=0;i<badges.length;i++){var s=badges[i];if(s.children.length>0)continue;var tx=(s.textContent||'').trim();"
                    + "if(tx==='Patrocinado'||tx==='Sponsored'||tx==='Anuncio'||tx==='Ad'){tr.style.setProperty('display','none','important');tr.dataset.orionAdHid='1';break;}}"
                    + "});"
                    + "}"
                    + "};"
                    + "run();setTimeout(run,1000);setTimeout(run,2500);"
                    + "if(window.MutationObserver){var mT=0;new MutationObserver(function(){if(mT)return;mT=setTimeout(function(){mT=0;run();},600);}).observe(document.documentElement,{childList:true,subtree:true});}"
                    + "}catch(e){}})();";
                NativeApi.InjectScript(tab.Host.Hwnd, js);
            }
            else if (isOutlook && themeSvc.Prefs.ShieldOn)
            {
                // HIDE OUTLOOK INBOX AD ROW AND RIGHT-RAIL AD/ANTI-ADBLOCK PANEL
                string js = "(function(){try{"
                    + "if(window.__orionMailFix)return;window.__orionMailFix=true;"
                    + "var st=document.getElementById('orionce-outlook-ads');"
                    + "if(!st){st=document.createElement('style');st.id='orionce-outlook-ads';"
                    + "st.textContent='[data-app-section=\"Ad\"],.o365-ad-container,.adContainer,iframe[title*=\"ad\" i]{display:none!important}';"
                    + "(document.head||document.documentElement).appendChild(st);}"
                    + "var run=function(){"
                    + "document.querySelectorAll('div[role=\"option\"],div[role=\"listitem\"],div[data-convid]').forEach(function(row){"
                    + "if(row.dataset.orionAdHid)return;"
                    + "var nodes=row.querySelectorAll('span,div');"
                    + "for(var i=0;i<nodes.length;i++){var n=nodes[i];if(n.children.length>0)continue;var tx=(n.textContent||'').trim();"
                    + "if(tx==='Anuncio'||tx==='Ad'||tx==='Patrocinado'||tx==='Sponsored'){row.style.setProperty('display','none','important');row.dataset.orionAdHid='1';break;}}"
                    + "});"
                    + "document.querySelectorAll('aside,div').forEach(function(el){"
                    + "if(el.dataset.orionAdHid||el.children.length>6)return;"
                    + "var r=el.getBoundingClientRect();if(r.width<100||r.width>320||r.height<180||r.left<window.innerWidth-360)return;"
                    + "var tx=(el.textContent||'');"
                    + "if(tx.indexOf('bloqueador de anuncios')!==-1||tx.indexOf('ad blocker')!==-1||tx.indexOf('Outlook sin publicidad')!==-1||tx.indexOf('ad-free Outlook')!==-1){"
                    + "el.style.setProperty('display','none','important');el.dataset.orionAdHid='1';}"
                    + "});"
                    + "};"
                    + "run();setTimeout(run,1200);setTimeout(run,3000);"
                    + "if(window.MutationObserver){var mT=0;new MutationObserver(function(){if(mT)return;mT=setTimeout(function(){mT=0;run();},700);}).observe(document.documentElement,{childList:true,subtree:true});}"
                    + "}catch(e){}})();";
                NativeApi.InjectScript(tab.Host.Hwnd, js);
            }
        }

        private void InjectMediaFloat(TabItem tab)
        {
            if (tab.IsInternal || tab.Host == null || tab.Host.Hwnd == IntPtr.Zero) return;
            if (Uri.TryCreate(tab.Url, UriKind.Absolute, out Uri? u) && u.IdnHost.EndsWith("youtube.com", StringComparison.OrdinalIgnoreCase))
                return;
            string js = "(function(){try{"
                + "if(window.__orionIdmFloat)return;window.__orionIdmFloat=true;"
                + "var btn=document.createElement('button');btn.type='button';btn.textContent='⬇ IDM';"
                + "btn.style.cssText='position:fixed;display:none;z-index:2147483647;background:#1E222B;color:#E6E9F0;border:1px solid #8AB4F8;border-radius:8px;padding:4px 10px;font:600 12px Segoe UI,sans-serif;cursor:pointer;box-shadow:0 4px 12px rgba(0,0,0,0.45);';"
                + "var cur='';btn.onclick=function(ev){ev.preventDefault();ev.stopPropagation();if(!cur)return;try{navigator.clipboard.writeText(cur);}catch(e){}btn.textContent='✓ URL copiada';setTimeout(function(){btn.textContent='⬇ IDM';},1400);};"
                + "document.documentElement.appendChild(btn);"
                + "document.addEventListener('mouseover',function(ev){var t=ev.target;if(t&&t.tagName==='VIDEO'){var s=t.currentSrc||t.src||'';if(!s){var so=t.querySelector('source[src]');if(so)s=so.src;}if(/^https?:\\/\\//i.test(s)){cur=s;var r=t.getBoundingClientRect();btn.style.left=Math.max(8,r.right-86)+'px';btn.style.top=Math.max(8,r.top+8)+'px';btn.style.display='block';}}});"
                + "document.addEventListener('mouseout',function(ev){if(ev.target&&ev.target.tagName==='VIDEO'&&ev.relatedTarget!==btn)setTimeout(function(){if(!btn.matches(':hover'))btn.style.display='none';},600);});"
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
            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(iconUrls))
            {
                foreach (string raw in iconUrls.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string u = raw.Trim();
                    if (!string.IsNullOrEmpty(u) && !u.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
                        candidates.Add(u);
                }
            }
            if (Uri.TryCreate(tab.Url, UriKind.Absolute, out Uri? pageUri) && pageUri.Scheme is "http" or "https")
            {
                string fallback = $"{pageUri.GetLeftPart(UriPartial.Authority)}/favicon.ico";
                if (!candidates.Contains(fallback, StringComparer.OrdinalIgnoreCase))
                    candidates.Add(fallback);
            }
            if (candidates.Count == 0) return;

            string key = candidates[0];
            if (key == tab.IconUrl && tab.Favicon != null) return;
            tab.IconUrl = key;

            _ = Task.Run(async () =>
            {
                foreach (string url in candidates)
                {
                    try
                    {
                        byte[] bytes = await http.GetByteArrayAsync(url);
                        if (bytes.Length == 0) continue;
                        using var ms = new MemoryStream(bytes);
                        var decoder = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                        if (decoder.Frames.Count == 0) continue;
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
                            if (tab.IconUrl != key) return;
                            tab.Favicon = best;
                            if (!isPriv && Uri.TryCreate(tab.Url, UriKind.Absolute, out var page) && page.Scheme is "http" or "https")
                                IconReady?.Invoke(page.GetLeftPart(UriPartial.Authority), best);
                        }, DispatcherPriority.Background);
                        return;
                    }
                    catch
                    {
                        // TRY NEXT CANDIDATE OR /favicon.ico FALLBACK
                    }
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

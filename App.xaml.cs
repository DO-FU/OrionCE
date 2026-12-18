using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using OrionCE.Bridge;
using OrionCE.Core;
using OrionCE.Models;
using OrionCE.Services;
using OrionCE.Views;

namespace OrionCE
{
    public partial class App : Application
    {
        private readonly long profId;
        private readonly EventBus evtBus = new();
        private readonly CoreLoop coreLp = new();
        private readonly CancellationTokenSource cts = new();
        private readonly Dictionary<IntPtr, PopupWin> popMap = new();
        private NativeApi.CreatePopupCb? popCreateCb;
        private NativeApi.PopupReadyCb? popReadyCb;
        private NativeApi.OpenUrlCb? openUrlCb;

        internal CancellationToken ShutdownToken => cts.Token;
        internal static long StartupProfId;
        internal static string? StartupUrl;

        public ThemeSvc ThemeSvc { get; }
        public ExtBridge ExtBridge { get; }
        public ExtSvc ExtSvc { get; }
        public DnrSvc DnrSvc { get; }
        public ShieldSvc ShieldSvc { get; }
        public TabSvc TabSvc { get; }
        public ChatSvc ChatSvc { get; }
        public EventBus EvtBus => evtBus;
        private readonly List<TabSvc> tabSvcs = new();
        public DownSvc? DownSvc { get; private set; }
        private MainWin? mainWin;

        public App()
        {
            profId = StartupProfId;
            ThemeSvc = new ThemeSvc();
            ExtBridge = new ExtBridge();
            ExtSvc = new ExtSvc(profId, ExtBridge, ThemeSvc);
            DnrSvc = new DnrSvc();
            ShieldSvc = new ShieldSvc();
            TabSvc = new TabSvc(profId, evtBus, ThemeSvc);
            tabSvcs.Add(TabSvc);
            ChatSvc = new ChatSvc();
            ExtSvc.Changed += OnExtsChanged;
        }

        public void RegisterTabSvc(TabSvc svc)
        {
            if (!tabSvcs.Contains(svc)) tabSvcs.Add(svc);
        }

        public void UnregisterTabSvc(TabSvc svc)
        {
            if (svc != TabSvc) _ = tabSvcs.Remove(svc);
        }

        private void DispatchTabEvent(UiEvt evt)
        {
            for (int i = 0; i < tabSvcs.Count; i++)
            {
                if (tabSvcs[i].OwnsTab(evt.TabId))
                {
                    tabSvcs[i].HandleEvent(evt, Dispatcher);
                    return;
                }
            }
            TabSvc.HandleEvent(evt, Dispatcher);
        }

        internal System.Threading.Tasks.Task FilterSetup { get; private set; } = System.Threading.Tasks.Task.CompletedTask;

        private void OnExtsChanged()
        {
            TabSvc.ReconfigureAllExtensions();
            FilterSetup = DnrSvc.SyncExtensionsAsync(ExtSvc.Installed, Dispatcher);
        }

        protected override async void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            DispatcherUnhandledException += (_, exArgs) =>
            {
                Diagnostics.Record(Incident.DispatcherError, exArgs.Exception);
                Program.Log($"DISPATCHER ERROR: {exArgs.Exception}");
            };

            Program.Log("ONSTARTUP BEGIN");

            // INITIALIZE NATIVE ORION CORE AND WEBKIT ENGINE
            string coreRes = NativeApi.InitOrionCore(profId);
            Program.Log($"INIT ORION CORE: {coreRes}");
            if (!string.Equals(coreRes, "OK", StringComparison.Ordinal))
            {
                Diagnostics.Record(Incident.CoreError);
                _ = MessageBox.Show($"Error al iniciar OrionCore: {coreRes}", "OrionCE", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
                return;
            }

            string engRes = NativeApi.LoadBrowserEngine("webkit");
            Program.Log($"LOAD ENGINE: {engRes}");
            if (!string.Equals(engRes, "OK", StringComparison.Ordinal))
            {
                Diagnostics.Record(Incident.EngineError);
                _ = MessageBox.Show($"Error al cargar WebKit: {engRes}", "OrionCE", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
                return;
            }

            // SET CLEAN USER AGENT AND COOKIE HARDENING FOR ORIONCE WINDOWS
            NativeApi.SetDefaultUserAgent(ThemeSvc.EffectiveUa());
            NativeApi.SetBlock3pCookies(ThemeSvc.Prefs.Block3pCook);
            ThemeSvc.Apply(this, profId);

            DownSvc = new DownSvc(profId, ThemeSvc, Dispatcher);
            ShieldSvc.Apply(ThemeSvc.Prefs.ShieldOn);
#if MEDIA_QA
            if (Environment.GetEnvironmentVariable("ORION_SHIELD_UPDATE_TEST") == "1")
            {
                (bool ok, string msg) = await ShieldSvc.UpdateListsAsync(ThemeSvc.Prefs.ShieldOn, Dispatcher);
                Program.Log($"SHIELD UPDATE QA ok={ok} rules={ShieldSvc.RuleCount} msg={msg}");
            }
#endif
            await ExtSvc.RefreshInstalledAsync();
#if MEDIA_QA
            if (Environment.GetEnvironmentVariable("ORION_DNR_TEST") == "1")
            {
                ExtSvc.Installed.Clear();
                ExtSvc.Installed.Add(new ExtItem { Id = "qa-mv3", Name = "Chrome MV3 fixture",
                    Scheme = "chrome-extension", UnpackDir = System.IO.Path.Combine(PortableEnv.DataDir, "DnrFixture") });
            }
            bool flyoutTest = Environment.GetEnvironmentVariable("ORION_FLYOUT_TEST") == "1";
            if (flyoutTest || Environment.GetEnvironmentVariable("ORION_TEST_DASHBOARD") == "1")
            {
                var fixture = System.IO.Path.Combine(PortableEnv.ExtDir, "ublock-origin.xpi");
                if (ExtSvc.Installed.Count == 0 && System.IO.File.Exists(fixture))
                {
                    await ExtBridge.InstallXpiAsync(profId, fixture);
                    await ExtSvc.RefreshInstalledAsync();
                }
                if (flyoutTest && ExtSvc.Installed.Count > 0 && !ExtSvc.Installed[0].IsPinned) ExtSvc.TogglePinned(ExtSvc.Installed[0]);
                if (!flyoutTest && ExtSvc.Installed.Count > 0)
                    StartupUrl = ExtSvc.Installed[0].OptionsUrl;
                Program.Log($"Dashboard QA installed={ExtSvc.Installed.Count} url={StartupUrl}");
            }
#endif
            FilterSetup = DnrSvc.SyncExtensionsAsync(ExtSvc.Installed, Dispatcher);

            // REGISTER NATIVE POPUP AND LINK ROUTING CALLBACKS
            popCreateCb = OnCreatePopup;
            popReadyCb = OnPopupReady;
            openUrlCb = OnOpenUrl;
            NativeApi.SetCreatePopupCallback(popCreateCb);
            NativeApi.SetPopupReadyCallback(popReadyCb);
            NativeApi.SetOpenURLCallback(openUrlCb);

            _ = evtBus.StartPump(Dispatcher, DispatchTabEvent, cts.Token);
            coreLp.Start(Dispatcher);

            mainWin = new MainWin(this);
            MainWindow = mainWin;
            mainWin.Show();
            Program.Log("MAINWIN SHOWN");
#if MEDIA_QA
            if (Environment.GetEnvironmentVariable("ORION_TEST_IMPORT") == "1")
                _ = Dispatcher.InvokeAsync(RunImportTest);
#endif
        }

#if MEDIA_QA
        private async void RunImportTest()
        {
            try
            {
                var options = new ImportOpts(true, true, false);
                var first = await ImportSvc.ImportSelectedAsync("Edge", profId, options);
                var second = await ImportSvc.ImportSelectedAsync("Edge", profId, options);
                var file = System.IO.Path.Combine(PortableEnv.DataDir, "MockBrowser", "sample.csv");
                var csv = await ImportSvc.ImportPasswordsCsvAsync(file, profId);
                var repeat = await ImportSvc.ImportPasswordsCsvAsync(file, profId);
                bool matched = NativeApi.ReadPasswords(profId).Exists(row => row.Url.Contains("fixture.invalid") && row.Pass == "abc,123");
                var invalid = await ImportSvc.ImportPasswordsCsvAsync(System.IO.Path.Combine(PortableEnv.DataDir, "MockBrowser", "invalid.csv"), profId);
                Diagnostics.Record(Incident.NavigationError, nativeCode: -7);
                string report = Diagnostics.Report();
                Program.Log($"INVALID QA {!invalid.Ok} report={report.Contains("InvalidCsv") && report.Contains("FFFFFFF9")}");
                Program.Log($"IMPORT QA {first.Ok}/{first.Added} repeat={second.Added} csv={csv.Added}/{repeat.Added} match={matched} report={report.Contains("ImportCompleted") && !report.Contains("fixture.invalid") && !report.Contains("abc,123")}");
            }
            catch (Exception e) { Program.Log($"IMPORT QA ERROR {e.GetType().Name}"); }
        }
#endif

        protected override void OnExit(ExitEventArgs e)
        {
            cts.Cancel();
            // CLEAR BROWSING DATA ON EXIT WHEN CONFIGURED BY USER
            if (ThemeSvc.Prefs.ClearOnExit)
                NativeApi.ClearBrowsingData(true, true, true);

            // CLEANLY STOP CORE WATCHER BEFORE DESTROYING NATIVE VIEWS
            coreLp.Stop();
            evtBus.Complete();

            TabSvc.Dispose();
            DownSvc?.Dispose();
            ShieldSvc.Dispose();
            ExtSvc.Dispose();
            ExtBridge.Dispose();
            ChatSvc.Dispose();
            if (!SyncSvc.WaitForWorker())
                Program.Log("SYNC WORKER SHUTDOWN TIMEOUT");
            NativeApi.ShutdownOrionCore();

            base.OnExit(e);
        }

        private NativeApi.PopupCreateResult OnCreatePopup(
            int reqW,
            int reqH,
            int reqX,
            int reqY,
            sbyte wantBar,
            sbyte wantResize,
            sbyte wantsPop,
            sbyte userGest,
            IntPtr origHwnd,
            string targetUrl)
        {
            bool isAuthPop = IsTrustedAuthPopup(targetUrl);

            if (ThemeSvc.Prefs.ShieldOn && ThemeSvc.Prefs.BlockPopups && !isAuthPop)
            {
                bool badUrl = ShieldSvc.ShouldBlockPopup(targetUrl);
                bool unsolic = userGest == 0;
                bool blankPop = wantsPop != 0 && (string.IsNullOrWhiteSpace(targetUrl) || targetUrl.StartsWith("about:blank", StringComparison.OrdinalIgnoreCase));
                if (badUrl || unsolic || blankPop)
                {
                    Program.Log($"SHIELD BLOCKED POPUP (bad={badUrl} unsol={unsolic} blank={blankPop})");
                    return new NativeApi.PopupCreateResult { ParentHwnd = IntPtr.Zero };
                }
            }

            // ROUTE STANDARD TARGET=_BLANK LINKS TO A NEW TAB; BLOCK FULL-SIZE AD POPUNDERS (KEEP AUTH/SMALL LOGIN POPUPS)
            if (mainWin != null && (wantsPop == 0 || reqW == 0 || reqW >= 620))
            {
                if (ThemeSvc.Prefs.ShieldOn && ThemeSvc.Prefs.BlockPopups && wantsPop != 0 && !isAuthPop)
                {
                    Program.Log("SHIELD BLOCKED CLICK POPUNDER");
                    return new NativeApi.PopupCreateResult { ParentHwnd = IntPtr.Zero };
                }
                if (!string.IsNullOrWhiteSpace(targetUrl))
                {
                    bool fg = userGest != 0 && ThemeSvc.Prefs.ActNewLink;
                    _ = Dispatcher.InvokeAsync(() => _ = TabSvc.NewTab(targetUrl, fg));
                }
                return new NativeApi.PopupCreateResult { ParentHwnd = IntPtr.Zero };
            }

            int w = reqW > 120 ? reqW : 520;
            int h = reqH > 120 ? reqH : 620;
            var pop = new PopupWin(
                w,
                h,
                targetUrl,
                u => _ = Dispatcher.InvokeAsync(() => _ = TabSvc.NewTab(u, true)),
                u => { if (DownSvc != null) _ = Dispatcher.InvokeAsync(() => _ = DownSvc.StartAcceleratedAsync(u, ThemeSvc.Prefs.IdmThreads)); });
            pop.Show();

            (WebViewHost host, NativeApi.BrowserCallbacks cbs) = WebViewHost.CreateDetached(DateTime.UtcNow.Ticks, evtBus);
            pop.BindHost(host);
            IntPtr hostHwnd = pop.Surface.HostHwnd;
            popMap[hostHwnd] = pop;
            pop.Closed += (_, _) => _ = popMap.Remove(hostHwnd);

            return new NativeApi.PopupCreateResult
            {
                ParentHwnd = hostHwnd,
                Callbacks = cbs
            };
        }

        private static bool IsTrustedAuthPopup(string? url)
        {
            if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
                return false;
            if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
                return false;
            string host = uri.IdnHost.ToLowerInvariant();
            string path = uri.AbsolutePath;
            return host is "accounts.google.com"
                or "login.microsoftonline.com"
                or "login.live.com"
                or "appleid.apple.com"
                || (host == "github.com" && path.StartsWith("/login", StringComparison.OrdinalIgnoreCase))
                || (host == "discord.com" && path.StartsWith("/oauth2", StringComparison.OrdinalIgnoreCase));
        }

        private void OnPopupReady(IntPtr parentHwnd, IntPtr viewHwnd)
        {
            if (popMap.TryGetValue(parentHwnd, out PopupWin? pop))
            {
                pop.AttachView(viewHwnd);
            }
        }

        private void OnOpenUrl(IntPtr origHwnd, string targetUrl, int disposition)
        {
            if (ThemeSvc.Prefs.ShieldOn && ThemeSvc.Prefs.BlockPopups && ShieldSvc.ShouldBlockPopup(targetUrl))
            {
                Program.Log($"SHIELD BLOCKED OPENURL");
                return;
            }
            bool fg = disposition != (int)OpenDisp.NewBgTab && ThemeSvc.Prefs.ActNewLink;
            _ = Dispatcher.InvokeAsync(() => _ = TabSvc.NewTab(targetUrl, fg));
        }
    }
}

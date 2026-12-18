using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using OrionCE.Bridge;
using OrionCE.Core;
using OrionCE.Models;
using OrionCE.Services;

namespace OrionCE.Views
{
    public sealed class BoolToAlignConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is bool b && b ? HorizontalAlignment.Left : HorizontalAlignment.Center;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            Binding.DoNothing;
    }

    public sealed record BookBarItem(string Name, string Url, double Width = 0, ImageSource? Icon = null, bool IsFolder = false, long FolderId = 0);
    public sealed record SugRow(string Kind, string Title, string Url);

    public partial class MainWin : Window, INotifyPropertyChanged
    {
        private static readonly string[] grpCols =
            { "#8AB4F8", "#6EE7B7", "#FCD34D", "#C4B5FD", "#F9A8D4", "#67E8F9" };
        private readonly App appRef;
        private readonly TabSvc tabSvc;
        private readonly ThemeSvc themeSvc;
        private readonly ChatSvc chatSvc;
        private readonly bool isPriv;
        private readonly bool ownSvc;
        private int grpIdx;
        private readonly ObservableCollection<ChatMsg> chatMsgs = new();
        private readonly List<BookBarItem> bookItems = new();
        private readonly Dictionary<string, ImageSource> bookIcons = new();
        private int visibleBooks;
        private readonly ObservableCollection<SugRow> sugItems = new();
        private List<(long Id, string Name, string Url)> bookCache = new();
        private List<(long Id, string Title, string Url, long Time)> histCache = new();
        private OrionCE.Models.TabItem? ctxTab;
        private string pageCtx = string.Empty;
        private bool isRailOpen;
        private bool isFull;
        private bool chatWasOpen;
        private bool dockSync;
        private readonly HashSet<string> dismissedCreds = new(StringComparer.OrdinalIgnoreCase);
        private bool syncTxt;
        private WindowState prevState = WindowState.Normal;
        private Win32Api.RECT prevRect;

        public bool IsRailOpen
        {
            get => isRailOpen;
            set
            {
                if (isRailOpen != value)
                {
                    isRailOpen = value;
                    Notify();
                }
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void Notify([CallerMemberName] string? prop = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
        }

        public MainWin(App app, bool isPrivate = false)
        {
            appRef = app;
            isPriv = isPrivate;
            ownSvc = isPrivate;
            themeSvc = app.ThemeSvc;
            chatSvc = app.ChatSvc;

            if (isPrivate)
            {
                tabSvc = new TabSvc(-1, app.EvtBus, themeSvc, true);
                app.RegisterTabSvc(tabSvc);
            }
            else
            {
                tabSvc = app.TabSvc;
            }

            InitializeComponent();

            if (isPriv)
            {
                Title = "OrionCE — Incógnito";
                IncogBadge.Visibility = Visibility.Visible;
                StartTitleTxt.Text = "OrionCE · Incógnito";
                StartEngineTxt.Text = "Modo Incógnito: cookies, historial y caché efímeros en memoria (nada se guarda en disco)";
            }

            HorizTabList.ItemsSource = tabSvc.Tabs;
            VertTabList.ItemsSource = tabSvc.Tabs;
            ChatList.ItemsSource = chatMsgs;
            DownList.ItemsSource = appRef.DownSvc?.Items;
            if (appRef.DownSvc != null)
            {
                appRef.DownSvc.Items.CollectionChanged += (_, args) =>
                {
                    if (args.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add && IsActive)
                        _ = Dispatcher.InvokeAsync(() => DownPopup.IsOpen = true, System.Windows.Threading.DispatcherPriority.Background);
                };
            }
            ExtPopList.ItemsSource = appRef.ExtSvc.Installed;
            PinnedExtList.ItemsSource = appRef.ExtSvc.Pinned;
            tabSvc.IconReady += OnBookIcon;
            SugList.ItemsSource = sugItems;

            CfgOverlay.Bind(themeSvc, tabSvc.ProfileId, url => tabSvc.OpenOrFocusInternal(url));
            ExtOverlay.Bind(appRef.ExtSvc, url => tabSvc.OpenOrFocusInternal(url));
            DownOverlay.Bind(appRef.DownSvc, themeSvc);

            SyncDockChatUi();

            tabSvc.ActiveChanged += OnActiveTabChanged;
            tabSvc.FullChanged += OnElementFullscreen;
            tabSvc.LastClosed += () => _ = Dispatcher.InvokeAsync(Close);
            tabSvc.CredCaptured += OnCredCaptured;
            themeSvc.Changed += ApplyLayoutMode;
            Activated += (_, _) => tabSvc.SyncExtensionTab();
            Loaded += OnLoaded;
#if MEDIA_QA
            if (Environment.GetEnvironmentVariable("ORION_BOOK_TEST") == "1")
            {
                themeSvc.Prefs.ShowBookBar = true;
                if (NativeApi.ReadBookmarks(tabSvc.ProfileId).Count == 0)
                    for (int i = 1; i <= 22; ++i)
                        NativeApi.CreateBookmark(tabSvc.ProfileId, "Referencia de diseño " + i, "https://example.org/" + i, 0);
            }
            if (Environment.GetEnvironmentVariable("ORION_FLYOUT_TEST") == "1")
                Loaded += async (_, _) =>
                {
                    await System.Threading.Tasks.Task.Delay(6500);
                    if (!IsVisible || appRef.ExtSvc.Installed.Count == 0) return;
                    var original = tabSvc.Tabs[0];
                    tabSvc.SelectTab(original);
                    void OpenAction() => OnPinnedExtClick(new Button { DataContext = appRef.ExtSvc.Installed[0] }, new RoutedEventArgs());
                    OpenAction();
                    await System.Threading.Tasks.Task.Delay(4500);
                    if (!IsVisible) return;
                    Activate();
                    tabSvc.NewTab("http://127.0.0.1:18771/second", true);
                    await System.Threading.Tasks.Task.Delay(2500);
                    if (!IsVisible) return;
                    OpenAction();
                    await System.Threading.Tasks.Task.Delay(4500);
                    if (!IsVisible) return;
                    Activate();
                    tabSvc.SelectTab(original);
                    original.Host?.Reload(false);
                    await System.Threading.Tasks.Task.Delay(3500);
                    if (IsVisible) OpenAction();
                };
#endif
            Closed += OnWinClosed;
            StateChanged += OnStateChanged;
        }

        private void OnWinClosed(object? sender, EventArgs e)
        {
            tabSvc.IconReady -= OnBookIcon;
            ComponentDispatcher.ThreadFilterMessage -= OnThreadFilterMsg;
            if (ownSvc)
            {
                appRef.UnregisterTabSvc(tabSvc);
                tabSvc.Dispose();
            }
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            ComponentDispatcher.ThreadFilterMessage -= OnThreadFilterMsg;
            ComponentDispatcher.ThreadFilterMessage += OnThreadFilterMsg;
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
            // ENABLE NATIVE WINDOWS 11 ROUNDED CORNERS & SUBTLE DROP SHADOW (LIKE EDGE)
            int cornerPref = Win32Api.DWMWCP_ROUND;
            try { _ = Win32Api.DwmSetWindowAttribute(hwnd, Win32Api.DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int)); } catch { }
            tabSvc.BindWindow(hwnd);
            tabSvc.BindSurface(BrowserSurf);
            PopDownDirTxt.Text = $"Guardar en: {PortableEnv.DownDir}";
            PopDownDirTxt.ToolTip = PortableEnv.DownDir;
            ApplyLayoutMode();
            if (!isPriv && !string.IsNullOrWhiteSpace(App.StartupUrl))
            {
                _ = tabSvc.NewTab(App.StartupUrl, true);

                return;
            }

            if (!isPriv && themeSvc.Prefs.StartMode == "session")
            {
                List<string> urls = tabSvc.LoadLastSession();
                if (urls.Count > 0)
                {
                    bool first = true;
                    foreach (string u in urls)
                    {
                        _ = tabSvc.NewTab(u, first);
                        first = false;
                    }
                    return;
                }
            }

            string startUrl = themeSvc.Prefs.StartMode == "home" ? themeSvc.Prefs.Homepage : "orionce://newtab";
            _ = tabSvc.NewTab(startUrl, true);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Win32Api.WM_GETMINMAXINFO)
            {
                // USE MONITOR AREA IN FULLSCREEN AND WORK AREA WHEN NORMAL MAXIMIZED
                ApplyMinMaxInfo(hwnd, lParam);
                handled = true;
            }
            return IntPtr.Zero;
        }

        private void ApplyMinMaxInfo(IntPtr hwnd, IntPtr lParam)
        {
            Win32Api.MINMAXINFO mmi = Marshal.PtrToStructure<Win32Api.MINMAXINFO>(lParam);
            IntPtr mon = Win32Api.MonitorFromWindow(hwnd, Win32Api.MONITOR_DEFAULTTONEAREST);
            if (mon != IntPtr.Zero)
            {
                var mi = new Win32Api.MONITORINFO { cbSize = Marshal.SizeOf<Win32Api.MONITORINFO>() };
                if (Win32Api.GetMonitorInfo(mon, ref mi))
                {
                    Win32Api.RECT rc = isFull ? mi.rcMonitor : mi.rcWork;
                    Win32Api.RECT rcM = mi.rcMonitor;
                    mmi.ptMaxPosition.x = Math.Abs(rc.Left - rcM.Left);
                    mmi.ptMaxPosition.y = Math.Abs(rc.Top - rcM.Top);
                    mmi.ptMaxSize.x = Math.Abs(rc.Right - rc.Left);
                    mmi.ptMaxSize.y = Math.Abs(rc.Bottom - rc.Top);
                }
            }

            PresentationSource? src = PresentationSource.FromVisual(this);
            double scaleX = src?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
            double scaleY = src?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;
            mmi.ptMinTrackSize.x = (int)(MinWidth * scaleX);
            mmi.ptMinTrackSize.y = (int)(MinHeight * scaleY);
            Marshal.StructureToPtr(mmi, lParam, true);
        }

        private void OnStateChanged(object? sender, EventArgs e)
        {
            if (isFull) return;
            // APPLYMINMAXINFO ALREADY BOUNDS MAXIMIZED WINDOW TO rcWork; KEEP ZERO MARGIN SO CHROME & CLOSE BUTTON SIT FLUSH LIKE EDGE.
            RootFrame.Margin = new Thickness(0);
            string geo = WindowState == WindowState.Maximized
                ? "M 2,0 H 9 V 7 M 0,2 H 7 V 9 H 0 Z"
                : "M 0,0 H 9 V 9 H 0 Z";
            Geometry g = Geometry.Parse(geo);
            MaxPathVert.Data = g;
            MaxPathHoriz.Data = g;
        }

        private void OnWinClosing(object? sender, CancelEventArgs e)
        {
            if (themeSvc.Prefs.ConfirmQuit && tabSvc.Tabs.Count > 1)
            {
                bool ok = M3Dialog.Confirm(
                    this,
                    "Confirmar cierre",
                    $"Tienes {tabSvc.Tabs.Count} pestañas abiertas. ¿Deseas cerrar OrionCE?",
                    "Cerrar OrionCE",
                    "Seguir aquí");
                if (!ok)
                {
                    e.Cancel = true;
                    return;
                }
            }
            tabSvc.SaveSession();
        }

        private static bool IsInteractiveSource(DependencyObject? node)
        {
            while (node != null)
            {
                if (node is System.Windows.Controls.Primitives.ButtonBase
                    or TextBox
                    or System.Windows.Controls.Primitives.Thumb
                    or FrameworkElement { DataContext: OrionCE.Models.TabItem })
                {
                    return true;
                }
                node = node is Visual or System.Windows.Media.Media3D.Visual3D
                    ? VisualTreeHelper.GetParent(node)
                    : LogicalTreeHelper.GetParent(node);
            }
            return false;
        }

        private void OnTitleDrag(object sender, MouseButtonEventArgs e)
        {
            if (isFull || e.ChangedButton != MouseButton.Left || IsInteractiveSource(e.OriginalSource as DependencyObject))
                return;
            if (e.ClickCount == 2)
                OnMaxClick(sender, e);
            else if (e.ButtonState == MouseButtonState.Pressed)
            {
                try { DragMove(); } catch { }
            }
        }

        private void OnThreadFilterMsg(ref MSG msg, ref bool handled)
        {
            const int wmLButtonDown = 0x0201;
            const int wmRButtonDown = 0x0204;
            const int wmKeyDown = 0x0100;
            const int wmSysDown = 0x0104;
            if (handled) return;

            IntPtr fg = Win32Api.GetForegroundWindow();
            IntPtr mine = new WindowInteropHelper(this).Handle;
            if (!IsActive && fg != mine) return;

            // CLEAR URLBOX FOCUS WHEN CLICKING INSIDE NATIVE WEBKIT HWND OR OUTSIDE WPF INPUTS
            if (msg.message == wmLButtonDown || msg.message == wmRButtonDown)
            {
                IntPtr host = BrowserSurf.HostHwnd;
                IntPtr view = tabSvc.ActiveTab?.Host?.Hwnd ?? IntPtr.Zero;
                bool clickedWeb = (host != IntPtr.Zero && (msg.hwnd == host || Win32Api.IsChild(host, msg.hwnd)))
                    || (view != IntPtr.Zero && (msg.hwnd == view || Win32Api.IsChild(view, msg.hwnd)));
                if (clickedWeb && UrlBox.IsKeyboardFocused)
                {
                    SugPopup.IsOpen = false;
                    Keyboard.ClearFocus();
                }
                return;
            }

            if (msg.message != wmKeyDown && msg.message != wmSysDown) return;
            if (CfgOverlay.Visibility == Visibility.Visible && CfgOverlay.IsCapturingKey) return;

            ModifierKeys mods = ModifierKeys.None;
            if ((Win32Api.GetKeyState(0x11) & 0x8000) != 0) mods |= ModifierKeys.Control;
            if ((Win32Api.GetKeyState(0x10) & 0x8000) != 0) mods |= ModifierKeys.Shift;
            if ((Win32Api.GetKeyState(0x12) & 0x8000) != 0) mods |= ModifierKeys.Alt;

            Key k = KeyInterop.KeyFromVirtualKey((int)msg.wParam);
            // LET WEBKIT TRAVERSE DOM INPUTS WITH TAB BEFORE WPF MOVES FOCUS TO TOOLBAR
            if (k == Key.Tab && (mods == ModifierKeys.None || mods == ModifierKeys.Shift))
            {
                IntPtr host = BrowserSurf.HostHwnd;
                IntPtr view = tabSvc.ActiveTab?.Host?.Hwnd ?? IntPtr.Zero;
                IntPtr focus = Win32Api.GetFocus();
                bool inWeb = (host != IntPtr.Zero && (msg.hwnd == host || Win32Api.IsChild(host, msg.hwnd) || focus == host || Win32Api.IsChild(host, focus)))
                    || (view != IntPtr.Zero && (msg.hwnd == view || Win32Api.IsChild(view, msg.hwnd) || focus == view || Win32Api.IsChild(view, focus)));
                if (inWeb && !UrlBox.IsKeyboardFocused)
                {
                    handled = true;
                    _ = Win32Api.TranslateMessage(ref msg);
                    _ = Win32Api.DispatchMessageW(ref msg);
                    return;
                }
            }
            if (HandleHotkey(mods, k))
                handled = true;
        }

        private void OnWinPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (CfgOverlay.Visibility == Visibility.Visible && CfgOverlay.IsCapturingKey)
                return;

            ModifierKeys mods = Keyboard.Modifiers;
            Key k = e.Key == Key.System ? e.SystemKey : e.Key;
            if (mods == ModifierKeys.Control && k == Key.Z && themeSvc.Prefs.CtrlZUndo && Keyboard.FocusedElement is not TextBox)
            {
                _ = tabSvc.ReopenClosed();
                e.Handled = true;
                return;
            }

            if (HandleHotkey(mods, k))
                e.Handled = true;
        }

        private bool HandleHotkey(ModifierKeys mods, Key k)
        {
            if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && k == Key.N)
            {
                OpenIncognitoWindow();
                return true;
            }
            if (KeyBind.Matches(themeSvc.GetKey("reopen_tab"), mods, k))
            {
                _ = tabSvc.ReopenClosed();
                return true;
            }
            if (KeyBind.Matches(themeSvc.GetKey("new_tab"), mods, k))
            {
                _ = tabSvc.NewTab(null, true);
                return true;
            }
            if (KeyBind.Matches(themeSvc.GetKey("close_tab"), mods, k))
            {
                if (tabSvc.ActiveTab != null) tabSvc.CloseTab(tabSvc.ActiveTab);
                return true;
            }
            if (KeyBind.Matches(themeSvc.GetKey("focus_url"), mods, k))
            {
                _ = UrlBox.Focus();
                UrlBox.SelectAll();
                return true;
            }
            if (KeyBind.Matches(themeSvc.GetKey("find_page"), mods, k))
            {
                ToggleFindBar(true);
                return true;
            }
            if (KeyBind.Matches(themeSvc.GetKey("reload"), mods, k))
            {
                tabSvc.ActiveTab?.Host?.Reload(false);
                return true;
            }
            if (KeyBind.Matches(themeSvc.GetKey("downloads"), mods, k))
            {
                tabSvc.OpenOrFocusInternal("orionce://downloads");
                return true;
            }
            if (KeyBind.Matches(themeSvc.GetKey("history"), mods, k))
            {
                tabSvc.OpenOrFocusInternal("orionce://history");
                return true;
            }
            if (KeyBind.Matches(themeSvc.GetKey("bookmarks"), mods, k))
            {
                tabSvc.OpenOrFocusInternal("orionce://bookmarks");
                return true;
            }
            if (KeyBind.Matches(themeSvc.GetKey("settings"), mods, k))
            {
                tabSvc.OpenOrFocusInternal("orionce://settings");
                return true;
            }
            if (KeyBind.Matches(themeSvc.GetKey("extensions"), mods, k))
            {
                tabSvc.OpenOrFocusInternal("orionce://extensions");
                return true;
            }
            if (KeyBind.Matches(themeSvc.GetKey("toggle_side"), mods, k))
            {
                OnToggleSideClick(this, new RoutedEventArgs());
                return true;
            }
            if (KeyBind.Matches(themeSvc.GetKey("toggle_chat"), mods, k))
            {
                OnToggleChatClick(this, new RoutedEventArgs());
                return true;
            }
            if (KeyBind.Matches(themeSvc.GetKey("fullscreen"), mods, k))
            {
                OnElementFullscreen(!isFull);
                return true;
            }
            if (KeyBind.Matches(themeSvc.GetKey("devtools"), mods, k))
            {
                tabSvc.ActiveTab?.Host?.OpenDevTools();
                return true;
            }

            if (mods == ModifierKeys.Control && k == Key.Tab && tabSvc.Tabs.Count > 1)
            {
                int curIdx = tabSvc.ActiveTab != null ? tabSvc.Tabs.IndexOf(tabSvc.ActiveTab) : 0;
                int nxt = (curIdx + 1) % tabSvc.Tabs.Count;
                tabSvc.SelectTab(tabSvc.Tabs[nxt]);
                return true;
            }
            if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && k == Key.Tab && tabSvc.Tabs.Count > 1)
            {
                int curIdx = tabSvc.ActiveTab != null ? tabSvc.Tabs.IndexOf(tabSvc.ActiveTab) : 0;
                int prv = (curIdx - 1 + tabSvc.Tabs.Count) % tabSvc.Tabs.Count;
                tabSvc.SelectTab(tabSvc.Tabs[prv]);
                return true;
            }
            if (mods == ModifierKeys.Control && themeSvc.Prefs.CtrlNumTab && tabSvc.Tabs.Count > 0)
            {
                int numIdx = -1;
                if (k >= Key.D1 && k <= Key.D9) numIdx = (int)(k - Key.D1);
                else if (k >= Key.NumPad1 && k <= Key.NumPad9) numIdx = (int)(k - Key.NumPad1);
                if (numIdx >= 0)
                {
                    int idx = numIdx == 8 ? tabSvc.Tabs.Count - 1 : Math.Min(numIdx, tabSvc.Tabs.Count - 1);
                    tabSvc.SelectTab(tabSvc.Tabs[idx]);
                    return true;
                }
            }

            if (k == Key.F5)
            {
                tabSvc.ActiveTab?.Host?.Reload(false);
                return true;
            }
            if (k == Key.Escape)
            {
                if (mods == ModifierKeys.Shift)
                {
                    OpenTaskManager();
                    return true;
                }
                if (FindBar.Visibility == Visibility.Visible)
                {
                    ToggleFindBar(false);
                    return true;
                }
                if (isFull && !themeSvc.Prefs.KeepEscFull)
                {
                    IntPtr hwnd = tabSvc.ActiveTab?.Host?.Hwnd ?? IntPtr.Zero;
                    if (hwnd != IntPtr.Zero)
                        NativeApi.RequestExitElementFullscreen(hwnd);
                    OnElementFullscreen(false);
                    return true;
                }
            }
            return false;
        }



        private void OnElementFullscreen(bool enter)
        {
            if (enter == isFull) return;
            isFull = enter;
            IntPtr winHwnd = new WindowInteropHelper(this).Handle;

            if (enter)
            {
                // PLACE WINDOW EXPLICITLY OVER FULL MONITOR RECT (INCLUDING TASKBAR)
                prevState = WindowState;
                _ = Win32Api.GetWindowRect(winHwnd, out prevRect);
                chatWasOpen = ChatDock.Visibility == Visibility.Visible;

                HorizStrip.Visibility = Visibility.Collapsed;
                TopBar.Visibility = Visibility.Collapsed;
                BookBar.Visibility = Visibility.Collapsed;
                VertRail.Visibility = Visibility.Collapsed;
                ChatDock.Visibility = Visibility.Collapsed;
                FindBar.Visibility = Visibility.Collapsed;
                ViewportCard.BorderThickness = new Thickness(0);
                ViewportCard.Margin = new Thickness(0);

                ResizeMode = ResizeMode.NoResize;
                WindowState = WindowState.Normal;
                Topmost = true;

                IntPtr mon = Win32Api.MonitorFromWindow(winHwnd, Win32Api.MONITOR_DEFAULTTONEAREST);
                var mi = new Win32Api.MONITORINFO { cbSize = Marshal.SizeOf<Win32Api.MONITORINFO>() };
                if (mon != IntPtr.Zero && Win32Api.GetMonitorInfo(mon, ref mi))
                {
                    Win32Api.RECT rc = mi.rcMonitor;
                    _ = Win32Api.SetWindowPos(
                        winHwnd,
                        Win32Api.HWND_TOPMOST,
                        rc.Left,
                        rc.Top,
                        rc.Right - rc.Left,
                        rc.Bottom - rc.Top,
                        Win32Api.SWP_FRAMECHANGED | Win32Api.SWP_SHOWWINDOW);
                }
            }
            else
            {
                // RESTORE PREVIOUS BOUNDS, NON-TOPMOST Z-ORDER, AND BROWSER CHROME
                Topmost = false;
                ResizeMode = ResizeMode.CanResize;
                int pw = Math.Max(860, prevRect.Right - prevRect.Left);
                int ph = Math.Max(560, prevRect.Bottom - prevRect.Top);
                _ = Win32Api.SetWindowPos(
                    winHwnd,
                    Win32Api.HWND_NOTOPMOST,
                    prevRect.Left,
                    prevRect.Top,
                    pw,
                    ph,
                    Win32Api.SWP_FRAMECHANGED | Win32Api.SWP_SHOWWINDOW);

                WindowState = prevState;
                ViewportCard.BorderThickness = new Thickness(0);
                ViewportCard.Margin = new Thickness(0);

                TopBar.Visibility = Visibility.Visible;
                if (chatWasOpen) ChatDock.Visibility = Visibility.Visible;
                ApplyLayoutMode();
                OnStateChanged(this, EventArgs.Empty);
            }

            IntPtr viewHwnd = tabSvc.ActiveTab?.Host?.Hwnd ?? IntPtr.Zero;
            _ = Dispatcher.InvokeAsync(() =>
            {
                BrowserSurf.SyncBounds(true);
                BrowserSurf.ForceRepaintBurst(viewHwnd);
            }, System.Windows.Threading.DispatcherPriority.Render);
        }

        private void ApplyLayoutMode()
        {
            if (isFull) return;

            tabSvc.SyncPerfPrefs();
            bool isVert = themeSvc.Prefs.IsVert;
            ViewportCard.Margin = new Thickness(0);
            ViewportCard.BorderThickness = new Thickness(0);
            VertRail.Visibility = isVert ? Visibility.Visible : Visibility.Collapsed;
            HorizStrip.Visibility = isVert ? Visibility.Collapsed : Visibility.Visible;
            ZenCaptionGroup.Visibility = isVert ? Visibility.Visible : Visibility.Collapsed;

            double targetW = IsRailOpen ? 244 : 58;
            AnimateWidth(VertRail, targetW, 150);
            NewTabLbl.Visibility = IsRailOpen ? Visibility.Visible : Visibility.Collapsed;

            RefreshBookBar();

            SearchOpt eng = SearchOpt.Find(themeSvc.Prefs.SearchId);
            bool isEn = string.Equals(themeSvc.Prefs.Lang, "en", StringComparison.OrdinalIgnoreCase);
            StartSearchBox.Tag = isEn ? $"Search with {eng.Name} or enter address..." : $"Buscar en {eng.Name} o escribir dirección...";
            StartEngineTxt.Text = $"Buscador activo: {eng.Name} ({eng.Tag}) · WebKit Nebula";
            RefreshProfileBadge();
            ApplyLanguage();
            SyncDockChatUi();
        }

        private void RefreshProfileBadge()
        {
            string name = "Default";
            foreach (var p in NativeApi.ReadProfiles())
            {
                if (p.Id == tabSvc.ProfileId && !string.IsNullOrWhiteSpace(p.Name))
                {
                    name = p.Name.Trim();
                    break;
                }
            }
            ProfInitTxt.Text = name.Length > 0 ? char.ToUpperInvariant(name[0]).ToString() : "P";
            ProfBtn.ToolTip = $"Perfil: {name}";
        }

        private void ApplyLanguage()
        {
            bool en = string.Equals(themeSvc.Prefs.Lang, "en", StringComparison.OrdinalIgnoreCase);
            bool pt = string.Equals(themeSvc.Prefs.Lang, "pt", StringComparison.OrdinalIgnoreCase);
            bool fr = string.Equals(themeSvc.Prefs.Lang, "fr", StringComparison.OrdinalIgnoreCase);

            UrlBox.Tag = en ? "Search or enter web address (Ctrl+L)"
                : pt ? "Pesquisar ou digitar endereço (Ctrl+L)"
                : fr ? "Rechercher ou saisir une adresse (Ctrl+L)"
                : "Buscar o escribir dirección web (Ctrl+L)";
            BackBtn.ToolTip = en ? "Back" : pt ? "Voltar" : fr ? "Précédent" : "Atrás";
            FwdBtn.ToolTip = en ? "Forward" : pt ? "Avançar" : fr ? "Suivant" : "Adelante";
            ReloadBtn.ToolTip = en ? "Reload (F5)" : pt ? "Recarregar (F5)" : fr ? "Actualiser (F5)" : "Recargar (F5)";
            DownBtn.ToolTip = en ? "Downloads (Ctrl+J)" : pt ? "Downloads (Ctrl+J)" : fr ? "Téléchargements (Ctrl+J)" : "Descargas (Ctrl+J)";
            ExtBtn.ToolTip = en ? "Extensions" : pt ? "Extensões" : fr ? "Extensions" : "Extensiones de Firefox y Chrome";
            MenuBtn.ToolTip = en ? "Settings and more" : pt ? "Configurações e mais" : fr ? "Paramètres et plus" : "Configuración y más";
            NewTabLbl.Text = en ? "New tab" : pt ? "Nova guia" : fr ? "Nouvel onglet" : "Nueva pestaña";
            TabGrpBtn.ToolTip = en ? "Tab groups" : pt ? "Grupos de guias" : fr ? "Groupes d'onglets" : "Grupos de pestañas";
        }

        private void OnProfileBtnClick(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu { PlacementTarget = ProfBtn };
            menu.Opened += OnMenuOpened;
            var profs = NativeApi.ReadProfiles();
            foreach (var p in profs)
            {
                bool active = p.Id == tabSvc.ProfileId;
                var mi = new MenuItem
                {
                    Header = active ? $"● {p.Name} (activo)" : p.Name,
                    IsEnabled = !active
                };
                long targetId = p.Id;
                mi.Click += (_, _) =>
                {
                    string? exe = Environment.ProcessPath;
                    if (!string.IsNullOrEmpty(exe))
                        _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, $"--profile {targetId}") { UseShellExecute = false });
                };
                _ = menu.Items.Add(mi);
            }
            _ = menu.Items.Add(new Separator());
            var manageMi = new MenuItem { Header = "Administrar perfiles..." };
            manageMi.Click += (_, _) => _ = tabSvc.NewTab("orionce://settings", true);
            _ = menu.Items.Add(manageMi);
            menu.IsOpen = true;
        }

        private void OnTabGroupsMenuClick(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu { PlacementTarget = TabGrpBtn };
            menu.Opened += OnMenuOpened;
            var cur = tabSvc.ActiveTab;

            if (cur != null)
            {
                var newMi = new MenuItem { Header = "Nuevo grupo con la pestaña actual..." };
                newMi.Click += (_, _) =>
                {
                    string? nm = M3Dialog.Prompt(this, "Nuevo grupo de pestañas", "Nombre del grupo:", cur.GroupName);
                    if (!string.IsNullOrWhiteSpace(nm))
                    {
                        string[] pal = { "#A8C7FA", "#A6E3A1", "#F9E2AF", "#F5C2E7", "#89DCEB", "#FAB387" };
                        string col = pal[Math.Abs(nm.GetHashCode()) % pal.Length];
                        tabSvc.SetTabGroup(cur, nm.Trim(), col);
                    }
                };
                _ = menu.Items.Add(newMi);
            }

            var grps = tabSvc.GetGroups();
            if (grps.Count > 0)
            {
                _ = menu.Items.Add(new Separator());
                foreach (var g in grps)
                {
                    string gName = g.Name;
                    string gCol = g.Color;
                    var sub = new MenuItem { Header = $"Grupo: {gName}" };
                    if (cur != null)
                    {
                        var addMi = new MenuItem { Header = "Añadir pestaña actual" };
                        addMi.Click += (_, _) => tabSvc.SetTabGroup(cur, gName, gCol);
                        _ = sub.Items.Add(addMi);
                    }
                    var togMi = new MenuItem { Header = "Contraer / expandir grupo" };
                    togMi.Click += (_, _) => tabSvc.ToggleGroupCollapse(gName);
                    _ = sub.Items.Add(togMi);
                    _ = menu.Items.Add(sub);
                }
            }

            if (cur != null && !string.IsNullOrEmpty(cur.GroupName))
            {
                _ = menu.Items.Add(new Separator());
                var rmMi = new MenuItem { Header = "Quitar pestaña actual del grupo" };
                rmMi.Click += (_, _) => tabSvc.RemoveFromGroup(cur);
                _ = menu.Items.Add(rmMi);
            }

            menu.IsOpen = true;
        }

        private void RefreshBookBar()
        {
            if (!themeSvc.Prefs.ShowBookBar)
            {
                BookBar.Visibility = Visibility.Collapsed;
                return;
            }

            bookItems.Clear();
            var folders = NativeApi.ReadBookmarkFolders(tabSvc.ProfileId);
            var marks = NativeApi.ReadBookmarksWithFolders(tabSvc.ProfileId);

            // FIND ALL CANDIDATE BOOKMARKS BAR ROOT FOLDERS (E.G. "Barra de favoritos" / "Bookmarks Bar")
            // AND PICK THE ONE WITH THE MOST ITEMS SO EMPTY DEFAULT FOLDERS NEVER HIDE IMPORTED FOLDERS
            long barRootId = 0;
            int bestCount = -1;
            foreach (var f in folders)
            {
                bool isBarName = f.Name.Equals("Barra de favoritos", StringComparison.OrdinalIgnoreCase)
                    || f.Name.Equals("Bookmarks Bar", StringComparison.OrdinalIgnoreCase)
                    || f.Name.Equals("Favorites bar", StringComparison.OrdinalIgnoreCase)
                    || f.Name.Equals("Favorites", StringComparison.OrdinalIgnoreCase);
                if (!isBarName) continue;
                int cnt = 0;
                foreach (var sf in folders) if (sf.ParentId == f.Id && sf.Id != f.Id) cnt++;
                foreach (var bm in marks) if (bm.FolderId == f.Id) cnt++;
                if (cnt > bestCount)
                {
                    bestCount = cnt;
                    barRootId = f.Id;
                }
            }

            // ADD TOP-LEVEL FOLDERS INSIDE BAR ROOT FIRST (LIKE EDGE)
            var topFolders = new HashSet<long>();
            foreach (var f in folders)
            {
                if (f.ParentId == barRootId && f.Id != barRootId && !string.IsNullOrWhiteSpace(f.Name))
                {
                    _ = topFolders.Add(f.Id);
                    bookItems.Add(new BookBarItem(f.Name, string.Empty, IsFolder: true, FolderId: f.Id));
                }
            }
            // ALSO SHOW ORPHAN ROOT FOLDERS WHEN BAR ROOT IS 0
            if (barRootId == 0)
            {
                var knownIds = new HashSet<long>();
                foreach (var f in folders) _ = knownIds.Add(f.Id);
                foreach (var f in folders)
                {
                    if (!topFolders.Contains(f.Id) && !knownIds.Contains(f.ParentId) && !string.IsNullOrWhiteSpace(f.Name))
                    {
                        _ = topFolders.Add(f.Id);
                        bookItems.Add(new BookBarItem(f.Name, string.Empty, IsFolder: true, FolderId: f.Id));
                    }
                }
            }

            // ADD DIRECT BOOKMARKS INSIDE BAR ROOT (OR UNASSIGNED BOOKMARKS)
            foreach (var b in marks)
            {
                if (string.IsNullOrWhiteSpace(b.Url)) continue;
                if (b.FolderId == barRootId || (barRootId != 0 && b.FolderId == 0))
                    bookItems.Add(new BookBarItem(string.IsNullOrWhiteSpace(b.Name) ? b.Url : b.Name, b.Url));
            }

            BookBar.Visibility = bookItems.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            LayoutBooks();
        }

        private ContextMenu BuildFolderMenu(long folderId, List<(long Id, string Name, long ParentId, bool IsInternal)> folders,
            List<(long Id, string Name, string Url, long FolderId)> marks)
        {
            var menu = new ContextMenu
            {
                MaxHeight = 520,
                Background = (Brush)FindResource("SurfaceContainerHigh"),
                Foreground = (Brush)FindResource("OnSurface")
            };
            FillFolderItems(menu.Items, folderId, folders, marks, 0);
            if (menu.Items.Count == 0)
                menu.Items.Add(new MenuItem { Header = "(Carpeta vacía)", IsEnabled = false });
            return menu;
        }

        private void FillFolderItems(ItemCollection target, long folderId,
            List<(long Id, string Name, long ParentId, bool IsInternal)> folders,
            List<(long Id, string Name, string Url, long FolderId)> marks, int depth)
        {
            if (depth > 6) return;
            foreach (var sub in folders)
            {
                if (sub.ParentId != folderId || sub.Id == folderId) continue;
                var subItem = new MenuItem
                {
                    Header = sub.Name,
                    Icon = new System.Windows.Shapes.Path
                    {
                        Data = Geometry.Parse("M 1,3 H 6 L 7.5,5 H 15 V 13 H 1 Z"),
                        Fill = (Brush)FindResource("Primary"),
                        Stretch = Stretch.Uniform,
                        Width = 14,
                        Height = 12
                    }
                };
                FillFolderItems(subItem.Items, sub.Id, folders, marks, depth + 1);
                if (subItem.Items.Count == 0)
                    subItem.Items.Add(new MenuItem { Header = "(Vacía)", IsEnabled = false });
                target.Add(subItem);
            }
            foreach (var b in marks)
            {
                if (b.FolderId != folderId || string.IsNullOrWhiteSpace(b.Url)) continue;
                var itemData = new BookBarItem(string.IsNullOrWhiteSpace(b.Name) ? b.Url : b.Name, b.Url);
                var img = new Image { Width = 16, Height = 16 };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                if (Uri.TryCreate(b.Url, UriKind.Absolute, out Uri? bu) && bu.Scheme is "http" or "https")
                {
                    string origin = bu.GetLeftPart(UriPartial.Authority);
                    if (bookIcons.TryGetValue(origin, out ImageSource? cached))
                        img.Source = cached;
                    else
                        EnsureMenuIcon(origin, img);
                }
                var mi = new MenuItem
                {
                    DataContext = itemData,
                    ToolTip = b.Url,
                    Icon = img,
                    Header = new TextBlock { Text = itemData.Name, MaxWidth = 320, TextTrimming = TextTrimming.CharacterEllipsis }
                };
                mi.Click += OnBookBarItemClick;
                target.Add(mi);
            }
        }

        private readonly Dictionary<string, List<Image>> menuIconWaiters = new(StringComparer.OrdinalIgnoreCase);

        private void EnsureMenuIcon(string origin, Image targetImg)
        {
            if (isPriv) return;
            lock (menuIconWaiters)
            {
                if (menuIconWaiters.TryGetValue(origin, out List<Image>? list))
                {
                    list.Add(targetImg);
                    return;
                }
                menuIconWaiters[origin] = new List<Image> { targetImg };
            }
            string cachePath = GetFavCachePath(origin);
            _ = System.Threading.Tasks.Task.Run(async () =>
            {
                System.Windows.Media.Imaging.BitmapFrame? best = null;
                try
                {
                    byte[] bytes;
                    if (System.IO.File.Exists(cachePath))
                        bytes = await System.IO.File.ReadAllBytesAsync(cachePath);
                    else
                        bytes = await favHttp.GetByteArrayAsync($"{origin}/favicon.ico");
                    if (bytes.Length == 0) return;
                    using var ms = new System.IO.MemoryStream(bytes);
                    var dec = System.Windows.Media.Imaging.BitmapDecoder.Create(
                        ms,
                        System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
                        System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                    if (dec.Frames.Count == 0) return;
                    best = dec.Frames[0];
                    foreach (var f in dec.Frames)
                        if (f.PixelWidth > best.PixelWidth) best = f;
                    best.Freeze();
                    if (!System.IO.File.Exists(cachePath))
                    {
                        WriteFileAtomic(cachePath, fs =>
                        {
                            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(best));
                            enc.Save(fs);
                        });
                    }
                }
                catch { }
                finally
                {
                    List<Image>? waiters;
                    lock (menuIconWaiters)
                    {
                        menuIconWaiters.TryGetValue(origin, out waiters);
                        _ = menuIconWaiters.Remove(origin);
                    }
                    if (best != null && waiters != null)
                    {
                        var frozen = best;
                        _ = Dispatcher.InvokeAsync(() =>
                        {
                            bookIcons[origin] = frozen;
                            foreach (Image img in waiters)
                                img.Source = frozen;
                        }, System.Windows.Threading.DispatcherPriority.Background);
                    }
                }
            });
        }

        private static readonly System.Net.Http.HttpClient favHttp = CreateFavHttp();
        private readonly HashSet<string> iconPending = new(StringComparer.OrdinalIgnoreCase);

        private static System.Net.Http.HttpClient CreateFavHttp()
        {
            var hc = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(6) };
            hc.DefaultRequestHeaders.UserAgent.ParseAdd(ThemeSvc.DefUa);
            return hc;
        }

        private static void WriteFileAtomic(string destPath, Action<System.IO.Stream> writer)
        {
            string tmp = $"{destPath}.{Guid.NewGuid():N}.tmp";
            try
            {
                using (var fs = System.IO.File.Create(tmp))
                    writer(fs);
                System.IO.File.Move(tmp, destPath, true);
            }
            catch
            {
                try { if (System.IO.File.Exists(tmp)) System.IO.File.Delete(tmp); } catch { }
            }
        }

        private static string GetFavCachePath(string origin)
        {
            string dir = System.IO.Path.Combine(PortableEnv.DataDir, "Favicons");
            _ = System.IO.Directory.CreateDirectory(dir);
            byte[] hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(origin.ToLowerInvariant()));
            return System.IO.Path.Combine(dir, Convert.ToHexString(hash)[..16] + ".png");
        }

        private void OnBookIcon(string origin, ImageSource icon)
        {
            if (isPriv || bookIcons.Count >= 512) return;
            bookIcons[origin] = icon;
            if (icon is System.Windows.Media.Imaging.BitmapSource bmp)
            {
                string path = GetFavCachePath(origin);
                _ = System.Threading.Tasks.Task.Run(() =>
                {
                    WriteFileAtomic(path, fs =>
                    {
                        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                        enc.Save(fs);
                    });
                });
            }
            if (BookBar.IsVisible) LayoutBooks();
        }

        private void EnsureBookIcon(string origin)
        {
            if (isPriv || bookIcons.ContainsKey(origin) || !iconPending.Add(origin)) return;
            string cachePath = GetFavCachePath(origin);
            _ = System.Threading.Tasks.Task.Run(async () =>
            {
                try
                {
                    byte[] bytes;
                    if (System.IO.File.Exists(cachePath))
                    {
                        bytes = await System.IO.File.ReadAllBytesAsync(cachePath);
                    }
                    else
                    {
                        bytes = await favHttp.GetByteArrayAsync($"{origin}/favicon.ico");
                    }
                    if (bytes.Length == 0) return;
                    using var ms = new System.IO.MemoryStream(bytes);
                    var dec = System.Windows.Media.Imaging.BitmapDecoder.Create(
                        ms,
                        System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
                        System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                    if (dec.Frames.Count == 0) return;
                    System.Windows.Media.Imaging.BitmapFrame best = dec.Frames[0];
                    foreach (var f in dec.Frames)
                    {
                        if (f.PixelWidth > best.PixelWidth) best = f;
                    }
                    best.Freeze();
                    if (!System.IO.File.Exists(cachePath))
                    {
                        WriteFileAtomic(cachePath, fs =>
                        {
                            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(best));
                            enc.Save(fs);
                        });
                    }
                    _ = Dispatcher.InvokeAsync(() =>
                    {
                        bookIcons[origin] = best;
                        if (BookBar.IsVisible) LayoutBooks();
                    }, System.Windows.Threading.DispatcherPriority.Background);
                }
                catch { }
            });
        }

        private void OnBookSize(object sender, SizeChangedEventArgs e) => LayoutBooks();

        private void LayoutBooks()
        {
            double room = BookBar.ActualWidth - 16;
            if (room <= 0) return;
            var visible = new List<BookBarItem>();
            var face = new Typeface(FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            foreach (var book in bookItems)
            {
                var text = new FormattedText(book.Name, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    face, 12, Brushes.Black, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                double width = Math.Ceiling(Math.Min(125, text.Width)) + 40;
                if (width + (visible.Count + 1 < bookItems.Count ? 30 : 0) > room) break;
                room -= width;
                ImageSource? icon = null;
                if (!book.IsFolder && Uri.TryCreate(book.Url, UriKind.Absolute, out var uri))
                {
                    string origin = uri.GetLeftPart(UriPartial.Authority);
                    if (!bookIcons.TryGetValue(origin, out icon))
                        EnsureBookIcon(origin);
                }
                visible.Add(book with { Width = width, Icon = icon });
            }
            visibleBooks = visible.Count;
            BookMore.Visibility = visibleBooks < bookItems.Count ? Visibility.Visible : Visibility.Collapsed;
            BookBarList.ItemsSource = visible;
        }

        private void OnBookMore(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu { PlacementTarget = BookMore,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, MaxHeight = 480,
                Background = (Brush)FindResource("SurfaceContainerHigh"), Foreground = (Brush)FindResource("OnSurface") };
            var folders = NativeApi.ReadBookmarkFolders(tabSvc.ProfileId);
            var marks = NativeApi.ReadBookmarksWithFolders(tabSvc.ProfileId);
            for (int i = visibleBooks; i < bookItems.Count; i++)
            {
                var book = bookItems[i];
                if (book.IsFolder)
                {
                    var sub = new MenuItem
                    {
                        Header = book.Name,
                        Icon = new System.Windows.Shapes.Path
                        {
                            Data = Geometry.Parse("M 1,3 H 6 L 7.5,5 H 15 V 13 H 1 Z"),
                            Fill = (Brush)FindResource("Primary"),
                            Stretch = Stretch.Uniform,
                            Width = 14,
                            Height = 12
                        }
                    };
                    FillFolderItems(sub.Items, book.FolderId, folders, marks, 0);
                    if (sub.Items.Count == 0)
                        sub.Items.Add(new MenuItem { Header = "(Vacía)", IsEnabled = false });
                    menu.Items.Add(sub);
                }
                else
                {
                    var item = new MenuItem { DataContext = book, ToolTip = book.Url,
                        Header = new TextBlock { Text = book.Name, MaxWidth = 320, TextTrimming = TextTrimming.CharacterEllipsis } };
                    item.Click += OnBookBarItemClick;
                    menu.Items.Add(item);
                }
            }
            menu.IsOpen = true;
        }

        private void OnMenuOpened(object sender, EventArgs e)
        {
            if (sender is System.Windows.Controls.Primitives.Popup { Child: UIElement child }) FadeIn(child, 115);
        }

        private static void AnimateWidth(FrameworkElement el, double to, int ms)
        {
            if (!SystemParameters.ClientAreaAnimation) { el.Width = to; return; }
            if (Math.Abs(el.ActualWidth - to) < 0.5)
            {
                el.BeginAnimation(WidthProperty, null);
                el.Width = to;
                return;
            }
            var anim = new DoubleAnimation
            {
                To = to,
                Duration = TimeSpan.FromMilliseconds(ms),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            el.BeginAnimation(WidthProperty, anim);
        }

        private static void FadeIn(UIElement el, int ms = 130)
        {
            el.Visibility = Visibility.Visible;
            if (!SystemParameters.ClientAreaAnimation) return;
            var offset = new TranslateTransform();
            el.RenderTransform = offset;
            offset.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-5, 0, TimeSpan.FromMilliseconds(ms))
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            var anim = new DoubleAnimation
            {
                From = 0.0,
                To = 1.0,
                Duration = TimeSpan.FromMilliseconds(ms),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            el.BeginAnimation(OpacityProperty, anim);
        }

        private void SyncDockChatUi()
        {
            dockSync = true;
            ChatCfg c = themeSvc.Prefs.Chat;
            DockLocalBtn.IsChecked = c.Mode == ChatMode.Local;
            DockApiBtn.IsChecked = c.Mode == ChatMode.Api;
            ChatProvLbl.Text = c.Mode == ChatMode.Local
                ? $"Local · {c.LocalProv} ({c.LocalModel})"
                : $"API · {c.ApiProv} ({c.ApiModel})";
            dockSync = false;
        }

        private bool showingWebContent;

        private void OnActiveTabChanged(OrionCE.Models.TabItem? tab)
        {
            if (tab == null) return;

            if (!UrlBox.IsKeyboardFocused)
            {
                syncTxt = true;
                UrlBox.Text = FormatAddr(tab.Url);
                syncTxt = false;
            }

            BackBtn.IsEnabled = tab.CanBack;
            FwdBtn.IsEnabled = tab.CanForward;
            string icoKey = tab.IsLoading ? "IcoStop" : "IcoReload";
            ReloadTxt.Text = (string)FindResource(icoKey);

            if (tab.IsLoading && !tab.IsInternal)
            {
                LoadBar.Visibility = Visibility.Visible;
                LoadBar.Value = tab.Progress > 0 ? tab.Progress : 0.15;
            }
            else
            {
                LoadBar.Visibility = Visibility.Collapsed;
                LoadBar.Value = 0;
            }

            GoogleHelpBtn.Visibility = Uri.TryCreate(tab.Url, UriKind.Absolute, out var location)
                && location.Scheme == "https" && location.Host == "accounts.google.com"
                && location.AbsolutePath.EndsWith("/signin/rejected", StringComparison.OrdinalIgnoreCase)
                ? Visibility.Visible : Visibility.Collapsed;
            UrlBox.Padding = new Thickness(34, 0, GoogleHelpBtn.Visibility == Visibility.Visible ? 96 : 66, 0);
            if (tab.IsInternal || !showingWebContent)
                UpdateOverlays(tab);
            showingWebContent = !tab.IsInternal;
        }

        private void UpdateOverlays(OrionCE.Models.TabItem tab)
        {
            StartOverlay.Visibility = Visibility.Collapsed;
            CfgOverlay.Visibility = Visibility.Collapsed;
            ExtOverlay.Visibility = Visibility.Collapsed;
            DownOverlay.Visibility = Visibility.Collapsed;
            LibOverlay.Visibility = Visibility.Collapsed;

            if (!tab.IsInternal)
            {
                BrowserSurf.Visibility = Visibility.Visible;
                _ = Dispatcher.InvokeAsync(() => BrowserSurf.SyncBounds(true), System.Windows.Threading.DispatcherPriority.Render);
                return;
            }

            // PUSH NATIVE VIEW BACK ON INTERNAL PAGES SO OVERLAY IS VISIBLE
            BrowserSurf.HideAll();
            BrowserSurf.Visibility = Visibility.Collapsed;
            FindBar.Visibility = Visibility.Collapsed;

            if (string.Equals(tab.Url, "orionce://settings", StringComparison.OrdinalIgnoreCase))
            {
                CfgOverlay.Bind(themeSvc, tabSvc.ProfileId, url => tabSvc.OpenOrFocusInternal(url));
                FadeIn(CfgOverlay);
            }
            else if (string.Equals(tab.Url, "orionce://extensions", StringComparison.OrdinalIgnoreCase))
            {
                FadeIn(ExtOverlay);
            }
            else if (string.Equals(tab.Url, "orionce://downloads", StringComparison.OrdinalIgnoreCase))
            {
                DownOverlay.Bind(appRef.DownSvc, themeSvc);
                FadeIn(DownOverlay);
            }
            else if (string.Equals(tab.Url, "orionce://history", StringComparison.OrdinalIgnoreCase))
            {
                LibOverlay.Bind(tabSvc, false);
                FadeIn(LibOverlay);
            }
            else if (string.Equals(tab.Url, "orionce://bookmarks", StringComparison.OrdinalIgnoreCase))
            {
                LibOverlay.Bind(tabSvc, true);
                FadeIn(LibOverlay);
            }
            else
            {
                FadeIn(StartOverlay);
            }
        }

        private void ToggleFindBar(bool open)
        {
            if (tabSvc.ActiveTab?.IsInternal == true) return;
            FindBar.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            if (open)
            {
                _ = FindBox.Focus();
                FindBox.SelectAll();
            }
            else
            {
                IntPtr hwnd = tabSvc.ActiveTab?.Host?.Hwnd ?? IntPtr.Zero;
                if (hwnd != IntPtr.Zero) NativeApi.StopFindInPage(hwnd, true);
            }
        }

        private void RunFind(bool forward, bool next)
        {
            IntPtr hwnd = tabSvc.ActiveTab?.Host?.Hwnd ?? IntPtr.Zero;
            string q = FindBox.Text;
            if (hwnd != IntPtr.Zero && !string.IsNullOrEmpty(q))
                NativeApi.FindInPage(hwnd, q, forward, next);
        }

        private void OnFindKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) RunFind(true, true);
        }

        private void OnFindNextClick(object sender, RoutedEventArgs e) => RunFind(true, true);

        private void OnFindPrevClick(object sender, RoutedEventArgs e) => RunFind(false, true);

        private void OnFindCloseClick(object sender, RoutedEventArgs e) => ToggleFindBar(false);

        private void OnMinClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

        private void OnMaxClick(object sender, RoutedEventArgs e) =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

        private void OnCloseWinClick(object sender, RoutedEventArgs e) => Close();

        private void OnToggleThemeClick(object sender, RoutedEventArgs e) => themeSvc.ToggleDarkLight(Application.Current, tabSvc.ProfileId);

        private void OnToggleSideClick(object sender, RoutedEventArgs e)
        {
            if (!themeSvc.Prefs.IsVert)
            {
                themeSvc.SetVert(true);
                return;
            }

            IsRailOpen = !IsRailOpen;
            ApplyLayoutMode();
        }

        private void OnGoogleHelp(object sender, RoutedEventArgs e) =>
            _ = tabSvc.NewTab("https://support.google.com/accounts/answer/7675428?hl=es", true);

        private void OnNewTabClick(object sender, RoutedEventArgs e) => _ = tabSvc.NewTab(null, true);

        private Point dragStart;
        private FrameworkElement? dragSource;
        private OrionCE.Models.TabItem? movingTab;

        private void OnTabPreview(object sender, ToolTipEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: OrionCE.Models.TabItem tab })
                tabSvc.RefreshPreview(tab);
        }

        private void OnTabPress(object sender, MouseButtonEventArgs e)
        {
            dragSource = null;
            for (var node = e.OriginalSource as DependencyObject; node is Visual && node != sender; node = VisualTreeHelper.GetParent(node))
                if (node is System.Windows.Controls.Primitives.ButtonBase) return;
            dragSource = sender as FrameworkElement;
            dragStart = e.GetPosition(this);
        }

        private void OnTabMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed) { dragSource = null; return; }
            if (sender != dragSource || dragSource?.DataContext is not OrionCE.Models.TabItem tab) return;
            Vector delta = e.GetPosition(this) - dragStart;
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            movingTab = tab;
            var srcEl = dragSource;
            try { DragDrop.DoDragDrop(srcEl, new DataObject("OrionCE.Tab", tab.Id), DragDropEffects.Move); }
            finally
            {
                ClearDropHints();
                dragSource = null;
                movingTab = null;
            }
        }

        private void ClearDropHints()
        {
            foreach (OrionCE.Models.TabItem t in tabSvc.Tabs) t.IsDropHint = false;
        }

        // ONLY SHOW THE DROP MARKER WHILE DRAGGING; REORDER ONCE ON DROP TO AVOID CONTAINER REBUILD FLICKER.
        private void OnTabDragOver(object sender, DragEventArgs e)
        {
            if (movingTab != null && sender is FrameworkElement { DataContext: OrionCE.Models.TabItem target }
                && target.IsPinned == movingTab.IsPinned && target != movingTab)
            {
                e.Effects = DragDropEffects.Move;
                foreach (OrionCE.Models.TabItem t in tabSvc.Tabs) t.IsDropHint = ReferenceEquals(t, target);
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private void OnTabDrop(object sender, DragEventArgs e)
        {
            if (movingTab != null && sender is FrameworkElement el && el.DataContext is OrionCE.Models.TabItem target
                && target.IsPinned == movingTab.IsPinned && target != movingTab)
            {
                Point p = e.GetPosition(el);
                bool isVert = themeSvc.Prefs.IsVert;
                double pos = isVert ? p.Y : p.X;
                double size = Math.Max(1.0, isVert ? el.ActualHeight : el.ActualWidth);
                bool inCenter = pos > size * 0.25 && pos < size * 0.75;

                // EDGE-STYLE DRAG-ONTO-CENTER TO GROUP TABS AUTOMATICALLY
                if (inCenter && themeSvc.Prefs.TabGroupsOn)
                {
                    if (string.IsNullOrEmpty(target.GroupName))
                    {
                        string gName = "Grupo";
                        string gCol = grpCols[Math.Abs(target.Title.GetHashCode()) % grpCols.Length];
                        target.GroupName = gName;
                        target.GroupColor = gCol;
                    }
                    movingTab.GroupName = target.GroupName;
                    movingTab.GroupColor = target.GroupColor;
                    movingTab.IsGroupHide = false;
                }

                int from = tabSvc.Tabs.IndexOf(movingTab);
                int to = tabSvc.Tabs.IndexOf(target);
                if (from >= 0 && to >= 0)
                {
                    if (!inCenter)
                    {
                        if (from < to && pos < size / 2) to--;
                        else if (from > to && pos > size / 2) to++;
                    }
                    to = Math.Clamp(to, 0, tabSvc.Tabs.Count - 1);
                    if (from != to) tabSvc.Tabs.Move(from, to);
                }
            }
            ClearDropHints();
            e.Handled = true;
        }

        private void OnTabCardClick(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement el && el.DataContext is OrionCE.Models.TabItem tab)
                tabSvc.SelectTab(tab);
        }

        private void OnCloseTabClick(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (sender is FrameworkElement el && el.DataContext is OrionCE.Models.TabItem tab)
                tabSvc.CloseTab(tab);
        }

        private void OnBackClick(object sender, RoutedEventArgs e) => tabSvc.ActiveTab?.Host?.GoBack();

        private void OnFwdClick(object sender, RoutedEventArgs e) => tabSvc.ActiveTab?.Host?.GoForward();

        private void OnReloadClick(object sender, RoutedEventArgs e) => tabSvc.ActiveTab?.Host?.Reload(false);

        private void OnDevToolsClick(object sender, RoutedEventArgs e) => tabSvc.ActiveTab?.Host?.OpenDevTools();

        private void OnBookmarkClick(object sender, RoutedEventArgs e)
        {
            OrionCE.Models.TabItem? tab = tabSvc.ActiveTab;
            if (tab == null || tab.IsInternal) return;
            _ = NativeApi.CreateBookmark(tabSvc.ProfileId, tab.Title, tab.Url, 0);
            StarBtn.ToolTip = "Guardado en marcadores";
            RefreshBookBar();
        }

        private void OnBookBarItemClick(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement el || el.DataContext is not BookBarItem item) return;
            if (item.IsFolder)
            {
                var folders = NativeApi.ReadBookmarkFolders(tabSvc.ProfileId);
                var marks = NativeApi.ReadBookmarksWithFolders(tabSvc.ProfileId);
                var menu = BuildFolderMenu(item.FolderId, folders, marks);
                menu.PlacementTarget = el;
                menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                menu.IsOpen = true;
                return;
            }
            if (themeSvc.Prefs.OpenBookNew)
                _ = tabSvc.NewTab(item.Url, true);
            else
                tabSvc.Navigate(item.Url);
        }

        private void OnHistoryClick(object sender, RoutedEventArgs e) => tabSvc.OpenOrFocusInternal("orionce://history");

        private void OnBookmarksClick(object sender, RoutedEventArgs e) => tabSvc.OpenOrFocusInternal("orionce://bookmarks");

        private void OnUrlFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            bookCache = themeSvc.Prefs.SugBook ? NativeApi.ReadBookmarks(tabSvc.ProfileId) : new();
            histCache = themeSvc.Prefs.SugHist ? NativeApi.ReadHistory(tabSvc.ProfileId) : new();
            if (tabSvc.ActiveTab != null)
            {
                syncTxt = true;
                UrlBox.Text = tabSvc.ActiveTab.Url;
                syncTxt = false;
            }
            UrlBox.SelectAll();
        }

        private void OnUrlLostFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (!SugPopup.IsMouseOver)
                SugPopup.IsOpen = false;
            if (tabSvc.ActiveTab != null)
            {
                syncTxt = true;
                UrlBox.Text = FormatAddr(tabSvc.ActiveTab.Url);
                syncTxt = false;
            }
        }

        private string FormatAddr(string url)
        {
            if (themeSvc.Prefs.ShowFullUrl || url.StartsWith("orionce://", StringComparison.OrdinalIgnoreCase))
                return url;
            return Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && !string.IsNullOrEmpty(uri.Host) ? uri.Host : url;
        }

        private void OnUrlTextChanged(object sender, TextChangedEventArgs e)
        {
            if (syncTxt || !UrlBox.IsKeyboardFocused)
            {
                SugPopup.IsOpen = false;
                return;
            }

            string q = UrlBox.Text.Trim();
            sugItems.Clear();
            if (q.Length < 1)
            {
                SugPopup.IsOpen = false;
                return;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (themeSvc.Prefs.SugTabs)
            {
                foreach (OrionCE.Models.TabItem t in tabSvc.Tabs)
                {
                    if ((t.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || t.Url.Contains(q, StringComparison.OrdinalIgnoreCase))
                        && seen.Add(t.Url))
                    {
                        sugItems.Add(new SugRow("Pestaña", t.Title, t.Url));
                        if (sugItems.Count >= 8) break;
                    }
                }
            }

            if (sugItems.Count < 8 && themeSvc.Prefs.SugBook)
            {
                foreach (var b in bookCache)
                {
                    if ((b.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || b.Url.Contains(q, StringComparison.OrdinalIgnoreCase))
                        && seen.Add(b.Url))
                    {
                        sugItems.Add(new SugRow("Marcador", string.IsNullOrWhiteSpace(b.Name) ? b.Url : b.Name, b.Url));
                        if (sugItems.Count >= 8) break;
                    }
                }
            }

            if (sugItems.Count < 8 && themeSvc.Prefs.SugHist)
            {
                foreach (var h in histCache)
                {
                    if ((h.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || h.Url.Contains(q, StringComparison.OrdinalIgnoreCase))
                        && seen.Add(h.Url))
                    {
                        sugItems.Add(new SugRow("Historial", string.IsNullOrWhiteSpace(h.Title) ? h.Url : h.Title, h.Url));
                        if (sugItems.Count >= 8) break;
                    }
                }
            }

            SugPopup.IsOpen = sugItems.Count > 0;
        }

        private void OnSugItemClick(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement el || el.DataContext is not SugRow row) return;
            e.Handled = true;
            SugPopup.IsOpen = false;
            Keyboard.ClearFocus();
            _ = Dispatcher.InvokeAsync(() => tabSvc.Navigate(row.Url), DispatcherPriority.Input);
        }

        private void OnUrlKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                string raw = UrlBox.Text;
                SugPopup.IsOpen = false;
                tabSvc.Navigate(raw);
                Keyboard.ClearFocus();
            }
            else if (e.Key == Key.Escape)
            {
                SugPopup.IsOpen = false;
                e.Handled = true;
            }
        }

        private void OnNewIncogClick(object sender, RoutedEventArgs e) => OpenIncognitoWindow();

        private void OpenIncognitoWindow()
        {
            var win = new MainWin(appRef, true);
            win.Show();
        }

        private void OnTabRightClick(object sender, MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement el || el.DataContext is not OrionCE.Models.TabItem tab) return;
            ctxTab = tab;

            var cm = new ContextMenu();
            var pinMi = new MenuItem { Header = tab.IsPinned ? "Desfijar pestaña" : "Fijar pestaña" };
            pinMi.Click += (_, _) => tabSvc.TogglePin(tab);
            _ = cm.Items.Add(pinMi);

            if (themeSvc.Prefs.TabGroupsOn)
            {
                var grpMi = new MenuItem { Header = "Nuevo grupo de pestañas..." };
                grpMi.Click += (_, _) =>
                {
                    string? nm = M3Dialog.Prompt(this, "Nuevo grupo de pestañas", "Escribe un nombre para este grupo:", tab.GroupName);
                    if (!string.IsNullOrWhiteSpace(nm))
                    {
                        string col = grpCols[grpIdx % grpCols.Length];
                        grpIdx++;
                        tabSvc.SetTabGroup(tab, nm, col);
                    }
                };
                _ = cm.Items.Add(grpMi);

                List<(string Name, string Color)> grps = tabSvc.GetGroups();
                if (grps.Count > 0)
                {
                    var addMi = new MenuItem { Header = "Mover a grupo" };
                    foreach (var g in grps)
                    {
                        var exMi = new MenuItem { Header = g.Name };
                        string gName = g.Name;
                        string gCol = g.Color;
                        exMi.Click += (_, _) => tabSvc.SetTabGroup(tab, gName, gCol);
                        _ = addMi.Items.Add(exMi);
                    }
                    _ = cm.Items.Add(addMi);
                }

                if (!string.IsNullOrEmpty(tab.GroupName))
                {
                    string curGrp = tab.GroupName;
                    var colMi = new MenuItem { Header = $"Contraer / expandir grupo \"{curGrp}\"" };
                    colMi.Click += (_, _) => tabSvc.ToggleGroupCollapse(curGrp);
                    _ = cm.Items.Add(colMi);

                    var rmMi = new MenuItem { Header = "Quitar del grupo" };
                    rmMi.Click += (_, _) => tabSvc.RemoveFromGroup(tab);
                    _ = cm.Items.Add(rmMi);
                }
            }

            _ = cm.Items.Add(new Separator());

            var slpMi = new MenuItem { Header = tab.IsSleeping ? "Despertar pestaña" : "Suspender pestaña" };
            slpMi.Click += (_, _) =>
            {
                if (tab.IsSleeping) tabSvc.SelectTab(tab);
                else if (tab != tabSvc.ActiveTab && !tab.IsInternal)
                {
                    tab.IsSleeping = true;
                    tab.Host?.Dispose();
                    tab.Host = null;
                }
            };
            _ = cm.Items.Add(slpMi);

            var dupMi = new MenuItem { Header = "Duplicar pestaña" };
            dupMi.Click += (_, _) => _ = tabSvc.NewTab(tab.Url, true);
            _ = cm.Items.Add(dupMi);

            var othMi = new MenuItem { Header = "Cerrar otras pestañas" };
            othMi.Click += (_, _) =>
            {
                var copy = new List<OrionCE.Models.TabItem>(tabSvc.Tabs);
                foreach (OrionCE.Models.TabItem t in copy)
                {
                    if (t != tab) tabSvc.CloseTab(t);
                }
            };
            _ = cm.Items.Add(othMi);

            var allMi = new MenuItem { Header = "Cerrar todas las pestañas" };
            allMi.Click += (_, _) =>
            {
                var copy = new List<OrionCE.Models.TabItem>(tabSvc.Tabs);
                foreach (OrionCE.Models.TabItem t in copy)
                    tabSvc.CloseTab(t);
            };
            _ = cm.Items.Add(allMi);

            var clsMi = new MenuItem { Header = "Cerrar pestaña" };
            clsMi.Click += (_, _) => tabSvc.CloseTab(tab);
            _ = cm.Items.Add(clsMi);

            cm.PlacementTarget = el;
            cm.IsOpen = true;
            e.Handled = true;
        }

        private void OnCredCaptured(string url, string user, string pass)
        {
            _ = Dispatcher.InvokeAsync(() =>
            {
                string host = Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ? uri.Host : url;
                string credKey = $"{host}|{user}";
                if (dismissedCreds.Contains(credKey))
                    return;
                List<(long Id, string Url, string User, string Pass)> pwds = NativeApi.ReadPasswords(tabSvc.ProfileId, host);
                foreach (var p in pwds)
                {
                    if (string.Equals(p.User, user, StringComparison.Ordinal) && string.Equals(p.Pass, pass, StringComparison.Ordinal))
                        return;
                }

                bool ok = M3Dialog.Confirm(
                    this,
                    "Guardar contraseña",
                    $"¿Deseas guardar las credenciales para {host} ({user})?",
                    "Guardar",
                    "Ahora no");
                if (ok)
                    _ = NativeApi.SavePassword(tabSvc.ProfileId, url, user, pass);
                else
                    _ = dismissedCreds.Add(credKey);
            });
        }

        private void OnStartSearchKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                string raw = StartSearchBox.Text;
                _ = Dispatcher.InvokeAsync(() => tabSvc.Navigate(raw), DispatcherPriority.Input);
            }
        }

        private void OnStartSearchClick(object sender, RoutedEventArgs e) => tabSvc.Navigate(StartSearchBox.Text);

        private void OnQuickLinkClick(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement el && el.Tag is string url)
                tabSvc.Navigate(url);
        }

        private void OnDownloadsClick(object sender, RoutedEventArgs e) => DownPopup.IsOpen = !DownPopup.IsOpen;

        private void OnOpenDownMgrClick(object sender, RoutedEventArgs e)
        {
            DownPopup.IsOpen = false;
            tabSvc.OpenOrFocusInternal("orionce://downloads");
        }

        private void OnOpenDownDirClick(object sender, RoutedEventArgs e)
        {
            DownPopup.IsOpen = false;
            _ = Process.Start(new ProcessStartInfo(PortableEnv.DownDir) { UseShellExecute = true });
        }

        private void OnPopIdmKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) StartPopIdm();
        }

        private void OnPopIdmClick(object sender, RoutedEventArgs e) => StartPopIdm();

        private void OnPopIdmActiveClick(object sender, RoutedEventArgs e)
        {
            OrionCE.Models.TabItem? tab = tabSvc.ActiveTab;
            if (tab == null || tab.IsInternal || appRef.DownSvc == null) return;
            _ = appRef.DownSvc.StartAcceleratedAsync(tab.Url, themeSvc.Prefs.IdmThreads);
        }

        private void StartPopIdm()
        {
            string url = PopIdmBox.Text.Trim();
            if (string.IsNullOrEmpty(url) || appRef.DownSvc == null) return;
            PopIdmBox.Text = string.Empty;
            _ = appRef.DownSvc.StartAcceleratedAsync(url, themeSvc.Prefs.IdmThreads);
        }

        private void OnPopCancelDlClick(object sender, RoutedEventArgs e)
        {
            if (appRef.DownSvc != null && sender is FrameworkElement el && el.DataContext is OrionCE.Models.DownItem item)
                appRef.DownSvc.CancelOrPause(item, false);
        }

        private void OnPopOpenFileClick(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement el && el.DataContext is DownItem item)
                DownSvc.OpenFile(item);
        }

        private void OnExtBtnClick(object sender, RoutedEventArgs e)
        {
            ExtPopup.IsOpen = !ExtPopup.IsOpen;
        }

        private async void OnPinnedExtClick(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement el || el.DataContext is not ExtItem item) return;
            FrameworkElement anchor = ExtPopup.IsOpen || !el.IsLoaded ? ExtBtn : el;
            ExtPopup.IsOpen = false;
            if (item.HasPopup && item.IsEnabled && !tabSvc.IsPrivate)
            {
                if (!await tabSvc.PrepareActionAsync(item.Id) || !IsVisible || !anchor.IsLoaded || !item.IsEnabled) return;
                var target = tabSvc.ActiveTab?.Host?.Hwnd ?? IntPtr.Zero;
                var popup = new ExtensionFlyout(this, item.Name, item.PopupUrl, tabSvc.ProfileId, appRef.EvtBus, target, item.Id);
                popup.OpenAt(anchor);
            }
            else
            {
                tabSvc.OpenOrFocusInternal("orionce://extensions");
                ExtOverlay.ShowDetails(item);
            }
        }

        private void OnExtPropsClick(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement el || el.DataContext is not ExtItem item) return;
            ExtPopup.IsOpen = false;
            tabSvc.OpenOrFocusInternal("orionce://extensions");
            ExtOverlay.ShowDetails(item);
        }

        private void OnOpenExtMgrClick(object sender, RoutedEventArgs e)
        {
            ExtPopup.IsOpen = false;
            ExtOverlay.ShowList();
            tabSvc.OpenOrFocusInternal("orionce://extensions");
        }

        private void OnPinExtClick(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement el && el.DataContext is ExtItem item)
                appRef.ExtSvc.TogglePinned(item);
        }

        private void OnTogglePopExtClick(object sender, RoutedEventArgs e)
        {
            if (sender is CheckBox cb && cb.DataContext is ExtItem item)
                appRef.ExtSvc.ToggleEnabled(item, cb.IsChecked == true);
        }

        private void OnSettingsClick(object sender, RoutedEventArgs e) => tabSvc.OpenOrFocusInternal("orionce://settings");

        private void OnMainMenuClick(object sender, RoutedEventArgs e) => MainMenuPopup.IsOpen = !MainMenuPopup.IsOpen;

        private void OnMenuNewTabClick(object sender, RoutedEventArgs e)
        {
            MainMenuPopup.IsOpen = false;
            _ = tabSvc.NewTab(null, true);
        }

        private void OnMenuIncogClick(object sender, RoutedEventArgs e)
        {
            MainMenuPopup.IsOpen = false;
            OpenIncognitoWindow();
        }

        private void OnMenuHistClick(object sender, RoutedEventArgs e)
        {
            MainMenuPopup.IsOpen = false;
            tabSvc.OpenOrFocusInternal("orionce://history");
        }

        private void OnMenuBookClick(object sender, RoutedEventArgs e)
        {
            MainMenuPopup.IsOpen = false;
            tabSvc.OpenOrFocusInternal("orionce://bookmarks");
        }

        private void OnMenuDownClick(object sender, RoutedEventArgs e)
        {
            MainMenuPopup.IsOpen = false;
            tabSvc.OpenOrFocusInternal("orionce://downloads");
        }

        private void OnMenuExtClick(object sender, RoutedEventArgs e)
        {
            MainMenuPopup.IsOpen = false;
            ExtOverlay.ShowList();
            tabSvc.OpenOrFocusInternal("orionce://extensions");
        }

        private void OnMenuThemeClick(object sender, RoutedEventArgs e)
        {
            MainMenuPopup.IsOpen = false;
            themeSvc.ToggleDarkLight(Application.Current, tabSvc.ProfileId);
        }

        private void OnMenuFullClick(object sender, RoutedEventArgs e)
        {
            MainMenuPopup.IsOpen = false;
            OnElementFullscreen(!isFull);
        }

        private void OnMenuDevClick(object sender, RoutedEventArgs e)
        {
            MainMenuPopup.IsOpen = false;
            tabSvc.ActiveTab?.Host?.OpenDevTools();
        }

        private TaskMgrWin? taskMgrWin;

        private void OpenTaskManager()
        {
            if (taskMgrWin != null)
            {
                if (taskMgrWin.WindowState == WindowState.Minimized)
                    taskMgrWin.WindowState = WindowState.Normal;
                taskMgrWin.Activate();
                return;
            }
            taskMgrWin = new TaskMgrWin(tabSvc) { Owner = this };
            taskMgrWin.Closed += (_, _) => taskMgrWin = null;
            taskMgrWin.Show();
        }

        private void OnMenuTaskMgrClick(object sender, RoutedEventArgs e)
        {
            MainMenuPopup.IsOpen = false;
            OpenTaskManager();
        }

        private void OnMenuCfgClick(object sender, RoutedEventArgs e)
        {
            MainMenuPopup.IsOpen = false;
            tabSvc.OpenOrFocusInternal("orionce://settings");
        }

        private void OnToggleChatClick(object sender, RoutedEventArgs e)
        {
            if (ChatDock.Visibility == Visibility.Visible)
                ChatDock.Visibility = Visibility.Collapsed;
            else
                FadeIn(ChatDock);
            SyncDockChatUi();
        }

        private void OnDockSegChecked(object sender, RoutedEventArgs e)
        {
            if (dockSync) return;
            themeSvc.Prefs.Chat.Mode = DockLocalBtn.IsChecked == true ? ChatMode.Local : ChatMode.Api;
            themeSvc.Save();
            SyncDockChatUi();
        }

        private async void OnReadPageClick(object sender, RoutedEventArgs e)
        {
            IntPtr hwnd = tabSvc.ActiveTab?.Host?.Hwnd ?? IntPtr.Zero;
            if (hwnd == IntPtr.Zero)
            {
                ChatCtxLbl.Text = "Abre una página web para leer su contenido";
                return;
            }

            ChatCtxLbl.Text = "Leyendo página activa...";
            string txt = await chatSvc.ReadPageAsync(hwnd, 0);
            pageCtx = txt.Length > 10000 ? txt[..10000] : txt;
            ChatCtxLbl.Text = string.IsNullOrWhiteSpace(pageCtx)
                ? "Página sin texto extraíble"
                : $"Contexto adjunto ({pageCtx.Length} caracteres)";
        }

        private void OnChatKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
                SendChatPrompt();
        }

        private void OnSendChatClick(object sender, RoutedEventArgs e) => SendChatPrompt();

        private async void SendChatPrompt()
        {
            string prompt = ChatInputBox.Text.Trim();
            if (string.IsNullOrEmpty(prompt)) return;

            ChatInputBox.Text = string.Empty;
            chatMsgs.Add(new ChatMsg("Usuario", prompt, DateTime.Now));
            ChatScroll.ScrollToEnd();

            string reply;
            try
            {
                reply = await chatSvc.SendAsync(themeSvc.Prefs.Chat, prompt, pageCtx);
            }
            catch (Exception ex)
            {
                reply = $"Error al consultar proveedor: {ex.Message}";
            }

            chatMsgs.Add(new ChatMsg("OrionCE", reply, DateTime.Now));
            ChatScroll.ScrollToEnd();
        }
    }
}

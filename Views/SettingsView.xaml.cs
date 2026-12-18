using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;
using OrionCE.Bridge;
using OrionCE.Controls;
using OrionCE.Core;
using OrionCE.Models;
using OrionCE.Services;

namespace OrionCE.Views
{
    public sealed record ProfRow(long Id, string Name, string Info, bool IsDef, string Tint, bool CanDelete)
    {
        public string Initial => string.IsNullOrWhiteSpace(Name) ? "?" : System.Globalization.StringInfo.GetNextTextElement(Name).ToUpperInvariant();
    }
    public sealed record PwdRow(long Id, string Url, string User, string Pass);
    public sealed record KeyRow(string Id, string Label, string Combo);

    public partial class SettingsView : UserControl
    {
        private readonly ObservableCollection<ProfRow> profRows = new();
        private readonly ObservableCollection<PwdRow> pwdRows = new();
        private readonly ObservableCollection<KeyRow> keyRows = new();
        private ThemeSvc? themeSvc;
        private Action<string>? openUrl;
        private long profId;
        private bool isLoad;
        private string activeCat = "app";
        private string? capId;

        public bool IsCapturingKey => capId != null;

        public SettingsView()
        {
            InitializeComponent();
            Loaded += (_, _) => _ = Dispatcher.InvokeAsync(ApplyUiLang, System.Windows.Threading.DispatcherPriority.Background);
            ImpProvBox.SelectionChanged += (_, _) => RefreshSources();
            RefreshSources();
            ProfList.ItemsSource = profRows;
            PwdList.ItemsSource = pwdRows;
            KeyList.ItemsSource = keyRows;
        }

        public void Bind(ThemeSvc svc, long profileId, Action<string>? onOpenUrl = null)
        {
            themeSvc = svc;
            profId = profileId;
            openUrl = onOpenUrl;
            isLoad = true;

            SwatchList.ItemsSource = ThemeSvc.Swatches;

            // GENERAL
            SelectComboTag(StartModeBox, svc.Prefs.StartMode);
            SelectComboTag(NewTabModeBox, svc.Prefs.NewTabMode);
            HomeUrlBox.Text = svc.Prefs.Homepage;
            DlDirBox.Text = svc.Prefs.DlDir;
            AskDlChk.IsChecked = svc.Prefs.AskDlPath;
            AutoClrDlChk.IsChecked = svc.Prefs.AutoClearDl;
            SelectComboTag(LangBox, svc.Prefs.Lang);
            ConfirmQuitChk.IsChecked = svc.Prefs.ConfirmQuit;

            // APPEARANCE
            string mode = (svc.Prefs.ThemeMode ?? "system").Trim().ToLowerInvariant();
            ThemeBox.SelectedIndex = mode switch
            {
                "system" => 0,
                "light" => 1,
                "dark" => 2,
                _ => svc.Prefs.IsDark ? 2 : 1
            };
            TabModeBox.SelectedIndex = svc.Prefs.IsVert ? 0 : 1;
            ForceDarkWebChk.IsChecked = svc.Prefs.ForceDarkWeb;
            BookBarChk.IsChecked = svc.Prefs.ShowBookBar;
            SelectComboTag(FontBox, svc.Prefs.Font);
            SelectComboTag(WebStdBox, svc.Prefs.WebStdFont);
            SelectComboTag(WebSerifBox, svc.Prefs.WebSerifFont);
            SelectComboTag(WebSansBox, svc.Prefs.WebSansFont);
            SelectComboTag(WebMonoBox, svc.Prefs.WebMonoFont);

            // TABS & SLEEP PERFORMANCE
            SelectComboTag(SleepBox, svc.Prefs.SleepMins.ToString());
            BgPlayChk.IsChecked = svc.Prefs.BgPlayOn;
            NextTabChk.IsChecked = svc.Prefs.OpenNextToCur;
            HwAccelChk.IsChecked = svc.Prefs.HwAccel;
            SelectComboTag(IdmSegBox, svc.Prefs.IdmThreads.ToString());
            ShowFavChk.IsChecked = svc.Prefs.ShowFav;
            ActLinkChk.IsChecked = svc.Prefs.ActNewLink;
            RetLastChk.IsChecked = svc.Prefs.RetLastTab;
            ProtPinChk.IsChecked = svc.Prefs.ProtectPin;
            CloseLastChk.IsChecked = svc.Prefs.CloseWinLast;
            CtrlZChk.IsChecked = svc.Prefs.CtrlZUndo;
            CtrlNumChk.IsChecked = svc.Prefs.CtrlNumTab;
            TabGrpChk.IsChecked = svc.Prefs.TabGroupsOn;
            TabPrevChk.IsChecked = svc.Prefs.ShowTabPrev;
            TabMemChk.IsChecked = svc.Prefs.ShowTabMem;
            HwCodecTxt.Text = MediaProbeSvc.BuildSummary(svc.Prefs.HwAccel);

            // BROWSING
            FullUrlChk.IsChecked = svc.Prefs.ShowFullUrl;
            BookNewChk.IsChecked = svc.Prefs.OpenBookNew;
            KeepEscChk.IsChecked = svc.Prefs.KeepEscFull;
            SelectComboTag(MinFontBox, svc.Prefs.MinFontPx.ToString());

            // PASSWORDS
            OfferSaveChk.IsChecked = svc.Prefs.OfferSavePwd;
            OfferFillChk.IsChecked = svc.Prefs.OfferFillPwd;

            // PRIVACY & SITES
            ShieldChk.IsChecked = svc.Prefs.ShieldOn;
            PopBlkChk.IsChecked = svc.Prefs.BlockPopups;
            Blk3pChk.IsChecked = svc.Prefs.Block3pCook;
            ClrExitChk.IsChecked = svc.Prefs.ClearOnExit;
            if (Application.Current is App app)
                ShieldStatTxt.Text = app.ShieldSvc.LastStatus;
            SelectComboTag(TrackBox, svc.Prefs.TrackBlock.ToString());
            SelectComboTag(StripTrkBox, svc.Prefs.StripTrack.ToString());
            CustomUaBox.Text = svc.Prefs.CustomUa;
            HttpsChk.IsChecked = svc.Prefs.HttpsUp;
            JsToggle.IsChecked = svc.Prefs.JsOn;
            NoHistChk.IsChecked = svc.Prefs.DisableHist;

            // SEARCH & AUTOCOMPLETE
            SearchBox.ItemsSource = SearchOpt.All;
            SearchBox.SelectedValue = SearchOpt.Find(svc.Prefs.SearchId).Id;
            SugHistChk.IsChecked = svc.Prefs.SugHist;
            SugBookChk.IsChecked = svc.Prefs.SugBook;
            SugTabsChk.IsChecked = svc.Prefs.SugTabs;

            // ADVANCED
            FmtJsonChk.IsChecked = svc.Prefs.FormatJson;
            AllowCrxChk.IsChecked = svc.Prefs.AllowCrx;
            AllowXpiChk.IsChecked = svc.Prefs.AllowXpi;

            // CHAT IA (SEPARATE LOCAL AND API)
            ChatCfg chat = svc.Prefs.Chat;
            LocalChatBtn.IsChecked = chat.Mode == ChatMode.Local;
            ApiChatBtn.IsChecked = chat.Mode == ChatMode.Api;
            SelectComboTag(LocalProvBox, chat.LocalProv);
            EpBox.Text = chat.Endpoint;
            LocalModBox.Text = chat.LocalModel;
            SelectComboTag(ApiProvBox, chat.ApiProv);
            ApiModBox.Text = chat.ApiModel;
            KeyBox.Password = chat.ApiKey;

            // SELF-HOSTED DB SYNC
            SyncCfg sync = svc.Prefs.Sync;
            SyncUrlBox.Text = sync.ConnUrl;
            SyncProvBox.SelectedIndex = Math.Clamp(sync.Provider, 0, 2);
            SyncHostBox.Text = sync.Host;
            SyncPortBox.Text = sync.Port.ToString();
            SyncDbBox.Text = string.IsNullOrWhiteSpace(sync.Database) && sync.Provider == 0
                ? SyncSvc.DefaultSqlitePath()
                : sync.Database;
            SyncUserBox.Text = sync.User;
            SyncSslChk.IsChecked = sync.UseSsl;
            SyncVaultBox.Text = sync.Vault;

            Version? asmV = typeof(SettingsView).Assembly.GetName().Version;
            string verStr = asmV != null ? $"{asmV.Major}.{asmV.Minor}.{asmV.Build}" : "1.0.0";
            AboutVerTxt.Text = $"OrionCE v{verStr} · Core {NativeApi.GetOrionVersion()} (Perfil activo #{profId})";
            AboutEngTxt.Text = $"Motor: Nebula-WebKit {NativeApi.GetEngineVersion()} · JavaScriptCore · FFmpeg GPU/CPU · EME PlayReady / ClearKey / CDM";

            isLoad = false;
            _ = Dispatcher.InvokeAsync(ApplyUiLang, System.Windows.Threading.DispatcherPriority.Background);
            RefreshProfiles();
            RefreshPasswords();
            RefreshKeys();
            ApplyChatModeUi();
            ApplySyncProvUi();
            ApplyVisibleCards(false);
        }

        private void ApplyUiLang()
        {
            if (themeSvc != null) UiLang.Apply(this, themeSvc.Prefs.Lang);
        }

        private static void SelectComboTag(ComboBox box, string val)
        {
            for (int i = 0; i < box.Items.Count; i++)
            {
                if (box.Items[i] is ComboBoxItem cbi && string.Equals((string)cbi.Tag, val, StringComparison.OrdinalIgnoreCase))
                {
                    box.SelectedIndex = i;
                    return;
                }
            }
            if (box.Items.Count > 0) box.SelectedIndex = 0;
        }

        private void OnNavChecked(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement el && el.Tag is string cat && FilterBox != null)
            {
                activeCat = cat;
                FilterBox.Text = string.Empty;
                ApplyVisibleCards(true);
            }
        }

        private void OnOpenUrlClick(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement el && el.Tag is string url)
                openUrl?.Invoke(url);
        }

        private void OnFilterChanged(object sender, TextChangedEventArgs e) => ApplyVisibleCards(false);

        private void ApplyVisibleCards(bool animate)
        {
            if (AppCard == null) return;
            string q = FilterBox.Text.Trim();
            bool hasQ = !string.IsNullOrEmpty(q);

            if (hasQ)
            {
                GenCard.Visibility = ContainsAny(q, "general", "inicio", "principal", "salir", "cerrar", "descarga", "idioma", "importar", "predeterminado") ? Visibility.Visible : Visibility.Collapsed;
                ProfCard.Visibility = ContainsAny(q, "perfil", "perfiles", "cuenta", "usuario") ? Visibility.Visible : Visibility.Collapsed;
                AppCard.Visibility = ContainsAny(q, "tema", "oscuro", "claro", "sistema", "color", "fuente", "pestaña", "apariencia", "roboto", "marcadores") ? Visibility.Visible : Visibility.Collapsed;
                TabsCard.Visibility = ContainsAny(q, "sleep", "suspender", "segundo", "plano", "audio", "video", "pestaña", "ram", "fijar", "favicon", "ctrl") ? Visibility.Visible : Visibility.Collapsed;
                BrowsCard.Visibility = ContainsAny(q, "navegación", "url", "marcador", "esc", "pantalla", "accesibilidad", "fuente", "mínimo") ? Visibility.Visible : Visibility.Collapsed;
                PwdCard.Visibility = ContainsAny(q, "contraseña", "clave", "password", "llavero", "autocompletar") ? Visibility.Visible : Visibility.Collapsed;
                PrivCard.Visibility = ContainsAny(q, "privacidad", "javascript", "historial", "sitios", "anuncio", "rastreador", "https", "user-agent", "caché", "restablecer") ? Visibility.Visible : Visibility.Collapsed;
                SearchCard.Visibility = ContainsAny(q, "buscador", "google", "bing", "duck", "startpage", "brave", "autocomplet") ? Visibility.Visible : Visibility.Collapsed;
                ChatCard.Visibility = ContainsAny(q, "chat", "ia", "ollama", "api", "openai", "gemini", "anthropic", "modelo", "local") ? Visibility.Visible : Visibility.Collapsed;
                SyncCard.Visibility = ContainsAny(q, "sync", "sincron", "mysql", "mariadb", "postgres", "sqlite", "base", "datos") ? Visibility.Visible : Visibility.Collapsed;
                KeysCard.Visibility = ContainsAny(q, "atajo", "teclado", "shortcut", "ctrl", "tecla") ? Visibility.Visible : Visibility.Collapsed;
                AdvCard.Visibility = ContainsAny(q, "avanzado", "json", "extens", "crx", "xpi", "chrome", "firefox") ? Visibility.Visible : Visibility.Collapsed;
                AboutCard.Visibility = ContainsAny(q, "acerca", "versión", "nebula", "webkit", "motor") ? Visibility.Visible : Visibility.Collapsed;
            }
            else
            {
                SetPaneVis(GenCard, activeCat == "gen", animate);
                SetPaneVis(ProfCard, activeCat == "prof", animate);
                SetPaneVis(AppCard, activeCat == "app", animate);
                SetPaneVis(TabsCard, activeCat == "tabs", animate);
                SetPaneVis(BrowsCard, activeCat == "brows", animate);
                SetPaneVis(PwdCard, activeCat == "pwd", animate);
                SetPaneVis(PrivCard, activeCat == "priv", animate);
                SetPaneVis(SearchCard, activeCat == "search", animate);
                SetPaneVis(ChatCard, activeCat == "chat", animate);
                SetPaneVis(SyncCard, activeCat == "sync", animate);
                SetPaneVis(KeysCard, activeCat == "keys", animate);
                SetPaneVis(AdvCard, activeCat == "adv", animate);
                SetPaneVis(AboutCard, activeCat == "about", animate);
            }
        }

        private static void SetPaneVis(UIElement pane, bool show, bool animate)
        {
            if (!show)
            {
                pane.Visibility = Visibility.Collapsed;
                return;
            }

            pane.Visibility = Visibility.Visible;
            if (animate && SystemParameters.ClientAreaAnimation)
            {
                var shift = new System.Windows.Media.TranslateTransform();
                pane.RenderTransform = shift;
                shift.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
                    new DoubleAnimation(6, 0, TimeSpan.FromMilliseconds(140))
                    { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                var anim = new DoubleAnimation
                {
                    From = 0.0,
                    To = 1.0,
                    Duration = TimeSpan.FromMilliseconds(120),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                pane.BeginAnimation(OpacityProperty, anim);
            }
        }

        private static bool ContainsAny(string q, params string[] keys)
        {
            foreach (string k in keys)
            {
                if (k.Contains(q, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private void RefreshSources()
        {
            ImpProfileBox.Items.Clear();
            if (ImpProvBox.SelectedItem is not ComboBoxItem source) return;
            foreach (string path in ImportSvc.FindProfiles((string)source.Tag))
                ImpProfileBox.Items.Add(new ComboBoxItem { Content = Path.GetFileName(path), Tag = path });
            ImpProfileBox.IsEnabled = ImpProfileBox.Items.Count > 0;
            if (!ImpProfileBox.IsEnabled) ImpProfileBox.Items.Add(new ComboBoxItem { Content = "Sin perfiles detectados" });
            ImpProfileBox.SelectedIndex = 0;
        }

        private async void OnImportClick(object sender, RoutedEventArgs e)
        {
            if (ImpProvBox.SelectedItem is not ComboBoxItem item) return;
            string browser = (string)item.Tag;
            var opts = new ImportOpts(
                ImpBmChk.IsChecked == true,
                ImpHistChk.IsChecked == true,
                ImpSearchChk.IsChecked == true,
                themeSvc, (ImpProfileBox.SelectedItem as ComboBoxItem)?.Tag as string);
            string? csv = null;
            if (ImpPwdChk.IsChecked == true)
            {
                var dlg = new OpenFileDialog { Title = "Selecciona el CSV de contraseñas", Filter = "Archivo CSV (*.csv)|*.csv" };
                if (dlg.ShowDialog() != true) return;
                csv = dlg.FileName;
            }
            ImpBtn.IsEnabled = false;
            ImpStatTxt.Text = "Importando…";
            try
            {
                ImportRes result = csv != null && !opts.Bookmarks && !opts.History && !opts.Search
                    ? new(true, 0, 0, "") : await ImportSvc.ImportSelectedAsync(browser, profId, opts);
                bool ok = result.Ok;
                string status = result.Msg;
                if (csv != null)
                {
                    var passwords = await ImportSvc.ImportPasswordsCsvAsync(csv, profId);
                    ok &= passwords.Ok;
                    status = (status + " " + passwords.Msg).Trim();
                    RefreshPasswords();
                }
                ImpStatTxt.Text = status;
                ImpStatTxt.Foreground = (Brush)FindResource(ok ? "Success" : "Error");
                if (result.Ok && opts.Search) themeSvc?.NotifyChanged();
            }
            catch (Exception ex)
            {
                Diagnostics.Record(Incident.ImportError, ex);
                ImpStatTxt.Text = "Importación interrumpida. Revisa el informe de diagnóstico.";
            }
            finally { ImpBtn.IsEnabled = true; }
        }

        private void OnViewReport(object sender, RoutedEventArgs e)
        {
            ReportText.Visibility = Visibility.Visible;
            try { ReportText.Text = Diagnostics.Report(); ReportText.ScrollToEnd(); }
            catch (Exception) { ReportText.Text = "No se pudo leer el registro."; }
        }

        private void OnSaveReport(object sender, RoutedEventArgs e)
        {
            OnViewReport(sender, e);
            var dlg = new SaveFileDialog { FileName = "OrionCE-diagnostico.txt", Filter = "Informe (*.txt)|*.txt" };
            if (dlg.ShowDialog() != true) return;
            try { File.WriteAllText(dlg.FileName, ReportText.Text); }
            catch (Exception) { ReportText.Text = "No se pudo guardar el informe."; }
        }

        private void OnClearReport(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("¿Borrar el registro local de diagnóstico?", "OrionCE", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            try { Diagnostics.Clear(); OnViewReport(sender, e); }
            catch (Exception) { ReportText.Text = "No se pudo borrar el registro."; }
        }

        private void OnGenChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!isLoad) SaveGeneral();
        }

        private void OnGenClick(object sender, RoutedEventArgs e)
        {
            if (!isLoad) SaveGeneral();
        }

        private void OnHomeUrlLostFocus(object sender, RoutedEventArgs e)
        {
            if (!isLoad) SaveGeneral();
        }

        private void SaveGeneral()
        {
            if (themeSvc == null) return;
            if (StartModeBox.SelectedItem is ComboBoxItem sbi)
                themeSvc.Prefs.StartMode = (string)sbi.Tag;
            if (NewTabModeBox.SelectedItem is ComboBoxItem cbi)
                themeSvc.Prefs.NewTabMode = (string)cbi.Tag;
            themeSvc.Prefs.Homepage = string.IsNullOrWhiteSpace(HomeUrlBox.Text) ? "https://www.google.com" : HomeUrlBox.Text.Trim();
            themeSvc.Prefs.DlDir = DlDirBox.Text.Trim();
            themeSvc.Prefs.AskDlPath = AskDlChk.IsChecked == true;
            themeSvc.ApplyDownloads(profId);
            themeSvc.Prefs.AutoClearDl = AutoClrDlChk.IsChecked == true;
            bool langChanged = false;
            if (LangBox.SelectedItem is ComboBoxItem lbi)
            {
                string newLang = (string)lbi.Tag;
                langChanged = !string.Equals(themeSvc.Prefs.Lang, newLang, StringComparison.OrdinalIgnoreCase);
                themeSvc.Prefs.Lang = newLang;
            }
            themeSvc.Prefs.ConfirmQuit = ConfirmQuitChk.IsChecked == true;
            themeSvc.Save();
            // DEFER RETRANSLATION AND THEME NOTIFICATION OUT OF COMBOBOX SELECTION EVENTS.
            _ = Dispatcher.InvokeAsync(() =>
            {
                if (langChanged) UiLang.Apply(this, themeSvc.Prefs.Lang);
                themeSvc.NotifyChanged();
            }, System.Windows.Threading.DispatcherPriority.Background);
        }

        private void OnPickDlDirClick(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFolderDialog
            {
                Title = "Seleccionar carpeta de descargas",
                InitialDirectory = !string.IsNullOrWhiteSpace(DlDirBox.Text) && Directory.Exists(DlDirBox.Text) ? DlDirBox.Text : PortableEnv.DownDir
            };
            if (dlg.ShowDialog() == true)
            {
                DlDirBox.Text = dlg.FolderName;
                SaveGeneral();
            }
        }

        private void OnDefBrowserClick(object sender, RoutedEventArgs e)
        {
            _ = Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true });
        }

        private void RefreshProfiles()
        {
            profRows.Clear();
            foreach (var p in NativeApi.ReadProfiles())
            {
                string info = p.Id == profId ? "En uso" : "Disponible";
                if (p.IsDef) info += " · Predeterminado";
                var color = System.Text.RegularExpressions.Regex.Match(p.Icon ?? "", @"#[0-9a-fA-F]{6}\b");
                string tint = color.Success ? color.Value : p.Icon switch
                {
                    "purple" => "#7544B8", "emerald" => "#008263", "amber" => "#A86400", "rose" => "#B83963", _ => "#2646DE"
                };
                profRows.Add(new ProfRow(p.Id, p.Name, info, p.IsDef, tint, p.Id != profId && !p.IsDef));
            }
        }

        private void OnAddProfClick(object sender, RoutedEventArgs e)
        {
            string nm = NewProfBox.Text.Trim();
            if (string.IsNullOrEmpty(nm))
            {
                ProfStatTxt.Text = "Escribe un nombre para el perfil.";
                return;
            }
            foreach (var profile in profRows)
                if (string.Equals(nm, profile.Name, StringComparison.OrdinalIgnoreCase))
                {
                    ProfStatTxt.Text = "Ya hay un perfil con ese nombre.";
                    return;
                }
            string ic = ProfColBox.SelectedItem is ComboBoxItem cbi ? (string)cbi.Tag : "blue";
            long id = NativeApi.CreateProfile(nm, ic, "webkit");
            NewProfBox.Text = string.Empty;
            ProfStatTxt.Text = id > 0 ? $"Perfil '{nm}' creado (#{id})." : "No se pudo crear el perfil.";
            RefreshProfiles();
        }

        private void OnProfLaunchClick(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement el || el.DataContext is not ProfRow row) return;
            string? exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe))
                _ = Process.Start(new ProcessStartInfo(exe, $"--profile {row.Id}") { UseShellExecute = false });
        }

        private void OnProfDefClick(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement el || el.DataContext is not ProfRow row) return;
            NativeApi.SetDefaultProfile(row.Id);
            ProfStatTxt.Text = $"Perfil '{row.Name}' establecido como predeterminado.";
            RefreshProfiles();
        }

        private void OnProfDelClick(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement el || el.DataContext is not ProfRow row) return;
            if (row.Id == profId || profRows.Count <= 1)
            {
                ProfStatTxt.Text = "No puedes eliminar el perfil activo ni el único perfil.";
                return;
            }
            bool ok = NativeApi.DeleteProfile(row.Id);
            ProfStatTxt.Text = ok ? $"Perfil '{row.Name}' eliminado." : "No se pudo eliminar el perfil.";
            RefreshProfiles();
        }

        private void OnQuickToggleTheme(object sender, RoutedEventArgs e)
        {
            if (themeSvc == null) return;
            themeSvc.ToggleDarkLight(Application.Current, profId);
            isLoad = true;
            ThemeBox.SelectedIndex = themeSvc.Prefs.IsDark ? 2 : 1;
            isLoad = false;
        }

        private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isLoad || themeSvc == null || ThemeBox.SelectedItem is not ComboBoxItem item) return;
            themeSvc.SetThemeMode(Application.Current, (string)item.Tag, profId);
        }

        private void OnSwatchClick(object sender, RoutedEventArgs e)
        {
            if (themeSvc == null || sender is not FrameworkElement el || el.DataContext is not ColorSwatch sw) return;
            themeSvc.SetColorId(Application.Current, sw.Id, profId);
        }

        private void OnTabModeChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isLoad || themeSvc == null || TabModeBox.SelectedItem is not ComboBoxItem item) return;
            themeSvc.SetVert((string)item.Tag == "vert");
        }

        private void OnForceDarkWebClick(object sender, RoutedEventArgs e)
        {
            if (isLoad || themeSvc == null) return;
            themeSvc.Prefs.ForceDarkWeb = ForceDarkWebChk.IsChecked == true;
            themeSvc.Save();
        }

        private void OnBookBarClick(object sender, RoutedEventArgs e)
        {
            if (isLoad || themeSvc == null) return;
            themeSvc.SetShowBookBar(BookBarChk.IsChecked == true);
        }

        private void OnFontChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isLoad || themeSvc == null || FontBox.SelectedItem is not ComboBoxItem item) return;
            themeSvc.ApplyFont(Application.Current, (string)item.Tag, profId);
        }

        private void OnWebFontChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isLoad || themeSvc == null) return;
            if (WebStdBox.SelectedItem is ComboBoxItem std) themeSvc.Prefs.WebStdFont = (string)std.Tag;
            if (WebSerifBox.SelectedItem is ComboBoxItem srf) themeSvc.Prefs.WebSerifFont = (string)srf.Tag;
            if (WebSansBox.SelectedItem is ComboBoxItem sns) themeSvc.Prefs.WebSansFont = (string)sns.Tag;
            if (WebMonoBox.SelectedItem is ComboBoxItem fx) themeSvc.Prefs.WebMonoFont = (string)fx.Tag;
            themeSvc.ApplyWebFonts();
            themeSvc.Save();
        }

        private void OnPerfChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!isLoad) SavePerf();
        }

        private void OnPerfClick(object sender, RoutedEventArgs e)
        {
            if (!isLoad) SavePerf();
        }

        private void SavePerf()
        {
            if (themeSvc == null) return;
            if (SleepBox.SelectedItem is ComboBoxItem sbi && int.TryParse((string)sbi.Tag, out int mins))
                themeSvc.Prefs.SleepMins = mins;
            themeSvc.Prefs.BgPlayOn = BgPlayChk.IsChecked == true;
            themeSvc.Prefs.OpenNextToCur = NextTabChk.IsChecked == true;
            themeSvc.Prefs.HwAccel = HwAccelChk.IsChecked == true;
            if (IdmSegBox.SelectedItem is ComboBoxItem ibi && int.TryParse((string)ibi.Tag, out int segs))
                themeSvc.Prefs.IdmThreads = segs;
            themeSvc.Prefs.ShowFav = ShowFavChk.IsChecked == true;
            themeSvc.Prefs.ActNewLink = ActLinkChk.IsChecked == true;
            themeSvc.Prefs.RetLastTab = RetLastChk.IsChecked == true;
            themeSvc.Prefs.ProtectPin = ProtPinChk.IsChecked == true;
            themeSvc.Prefs.CloseWinLast = CloseLastChk.IsChecked == true;
            themeSvc.Prefs.CtrlZUndo = CtrlZChk.IsChecked == true;
            themeSvc.Prefs.CtrlNumTab = CtrlNumChk.IsChecked == true;
            themeSvc.Prefs.TabGroupsOn = TabGrpChk.IsChecked == true;
            themeSvc.Prefs.ShowTabPrev = TabPrevChk.IsChecked == true;
            themeSvc.Prefs.ShowTabMem = TabMemChk.IsChecked == true;
            HwCodecTxt.Text = MediaProbeSvc.BuildSummary(themeSvc.Prefs.HwAccel);
            themeSvc.Save();
            themeSvc.NotifyChanged();
        }

        private void OnBrowsClick(object sender, RoutedEventArgs e)
        {
            if (isLoad || themeSvc == null) return;
            themeSvc.Prefs.ShowFullUrl = FullUrlChk.IsChecked == true;
            themeSvc.Prefs.OpenBookNew = BookNewChk.IsChecked == true;
            themeSvc.Prefs.KeepEscFull = KeepEscChk.IsChecked == true;
            themeSvc.Save();
            themeSvc.NotifyChanged();
        }

        private void OnPwdPrefClick(object sender, RoutedEventArgs e)
        {
            if (isLoad || themeSvc == null) return;
            themeSvc.Prefs.OfferSavePwd = OfferSaveChk.IsChecked == true;
            themeSvc.Prefs.OfferFillPwd = OfferFillChk.IsChecked == true;
            themeSvc.Save();
        }

        private void RefreshPasswords()
        {
            pwdRows.Clear();
            string q = PwdSearchBox.Text.Trim();
            foreach (var p in NativeApi.ReadPasswords(profId, q))
                pwdRows.Add(new PwdRow(p.Id, p.Url, p.User, p.Pass));
        }

        private void OnPwdSearchChanged(object sender, TextChangedEventArgs e)
        {
            if (!isLoad) RefreshPasswords();
        }

        private void OnAddPwdClick(object sender, RoutedEventArgs e)
        {
            string site = PwdSiteBox.Text.Trim();
            string usr = PwdUserBox.Text.Trim();
            string pwd = PwdPassBox.Password;
            if (string.IsNullOrEmpty(site) || string.IsNullOrEmpty(usr) || string.IsNullOrEmpty(pwd))
            {
                PwdStatTxt.Text = "Completa sitio, usuario y contraseña.";
                return;
            }
            bool ok = NativeApi.SavePassword(profId, site, usr, pwd) > 0;
            if (ok)
            {
                PwdSiteBox.Text = string.Empty;
                PwdUserBox.Text = string.Empty;
                PwdPassBox.Password = string.Empty;
                PwdStatTxt.Text = "Credencial cifrada con DPAPI y guardada.";
                RefreshPasswords();
            }
            else
            {
                PwdStatTxt.Text = "Error al guardar credencial.";
            }
        }

        private void OnCopyPwdClick(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement el && el.DataContext is PwdRow row && !string.IsNullOrEmpty(row.Pass))
            {
                Clipboard.SetText(row.Pass);
                PwdStatTxt.Text = $"Contraseña de {row.User} copiada al portapapeles.";
            }
        }

        private void OnDelPwdClick(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement el && el.DataContext is PwdRow row)
            {
                NativeApi.DeletePassword(row.Id);
                PwdStatTxt.Text = $"Credencial para {row.Url} eliminada.";
                RefreshPasswords();
            }
        }

        private async void OnImpPwdClick(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "Importar contraseñas CSV",
                Filter = "Archivo CSV (*.csv)|*.csv|Todos (*.*)|*.*"
            };
            if (dlg.ShowDialog() != true) return;
            ImportRes res = await ImportSvc.ImportPasswordsCsvAsync(dlg.FileName, profId);
            PwdStatTxt.Text = res.Msg;
            RefreshPasswords();
        }

        private void OnExpPwdClick(object sender, RoutedEventArgs e)
        {
            var dlg = new SaveFileDialog
            {
                Title = "Exportar contraseñas CSV",
                FileName = "orionce_passwords.csv",
                Filter = "Archivo CSV (*.csv)|*.csv"
            };
            if (dlg.ShowDialog() != true) return;
            (bool _, string msg) = ImportSvc.ExportPasswordsCsv(profId, dlg.FileName);
            PwdStatTxt.Text = msg;
        }

        private void OnCookieOptClick(object sender, RoutedEventArgs e)
        {
            if (isLoad || themeSvc == null) return;
            themeSvc.Prefs.Block3pCook = Blk3pChk.IsChecked == true;
            themeSvc.Prefs.ClearOnExit = ClrExitChk.IsChecked == true;
            NativeApi.SetBlock3pCookies(themeSvc.Prefs.Block3pCook);
            themeSvc.Save();
            PrivMsgTxt.Text = themeSvc.Prefs.Block3pCook
                ? "Cookies de terceros bloqueadas (ITP activo)."
                : "Cookies de terceros permitidas.";
        }

        private void OnClearDataNowClick(object sender, RoutedEventArgs e)
        {
            NativeApi.ClearBrowsingData(true, true, true);
            NativeApi.ClearHistory(profId);
            PrivMsgTxt.Text = "Cookies, caché, storage e historial eliminados de WebKit.";
        }

        private void OnShieldClick(object sender, RoutedEventArgs e)
        {
            if (isLoad || themeSvc == null) return;
            themeSvc.Prefs.ShieldOn = ShieldChk.IsChecked == true;
            themeSvc.Prefs.BlockPopups = PopBlkChk.IsChecked == true;
            themeSvc.Save();
            if (Application.Current is App app)
            {
                app.ShieldSvc.Apply(themeSvc.Prefs.ShieldOn);
                ShieldStatTxt.Text = app.ShieldSvc.LastStatus;
            }
        }

        private async void OnUpdShieldClick(object sender, RoutedEventArgs e)
        {
            if (Application.Current is not App app || themeSvc == null) return;
            UpdShieldBtn.IsEnabled = false;
            ShieldStatTxt.Text = "Descargando listas EasyList / uBlock / AdGuard...";
            (bool _, string msg) = await app.ShieldSvc.UpdateListsAsync(themeSvc.Prefs.ShieldOn, Dispatcher);
            ShieldStatTxt.Text = msg;
            UpdShieldBtn.IsEnabled = true;
        }

        private void OnPrivacyChanged(object sender, RoutedEventArgs e)
        {
            if (!isLoad) SavePrivacy();
        }

        private void OnPrivacyComboChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!isLoad) SavePrivacy();
        }

        private void SavePrivacy()
        {
            if (themeSvc == null) return;
            bool jsOn = JsToggle.IsChecked == true;
            int minPx = 0;
            if (MinFontBox.SelectedItem is ComboBoxItem cbi && int.TryParse((string)cbi.Tag, out int p))
                minPx = p;
            int trk = 1;
            if (TrackBox.SelectedItem is ComboBoxItem tbi && int.TryParse((string)tbi.Tag, out int t))
                trk = t;
            int strp = 1;
            if (StripTrkBox.SelectedItem is ComboBoxItem sbi && int.TryParse((string)sbi.Tag, out int s))
                strp = s;
            themeSvc.Prefs.StripTrack = strp;
            bool httpsUp = HttpsChk.IsChecked == true;
            bool noHist = NoHistChk.IsChecked == true;
            themeSvc.SetPrivacy(jsOn, minPx, trk, httpsUp, noHist, profId);
        }

        private void OnSaveUaClick(object sender, RoutedEventArgs e)
        {
            if (themeSvc == null) return;
            themeSvc.Prefs.CustomUa = CustomUaBox.Text.Trim();
            NativeApi.SetDefaultUserAgent(themeSvc.EffectiveUa());
            themeSvc.Save();
            PrivMsgTxt.Text = "User-Agent actualizado para nuevas pestañas.";
        }

        private void OnResetUaClick(object sender, RoutedEventArgs e)
        {
            if (themeSvc == null) return;
            CustomUaBox.Text = string.Empty;
            themeSvc.Prefs.CustomUa = string.Empty;
            NativeApi.SetDefaultUserAgent(themeSvc.EffectiveUa());
            themeSvc.Save();
            PrivMsgTxt.Text = "User-Agent restaurado a Chrome 152 Windows.";
        }

        private void OnClearHistClick(object sender, RoutedEventArgs e)
        {
            NativeApi.ClearHistory(profId);
            PrivMsgTxt.Text = "Historial eliminado correctamente";
        }

        private void OnClearCacheClick(object sender, RoutedEventArgs e)
        {
            long freed = 0;
            try
            {
                if (Directory.Exists(PortableEnv.CacheDir))
                {
                    foreach (string f in Directory.EnumerateFiles(PortableEnv.CacheDir, "*", SearchOption.AllDirectories))
                    {
                        try
                        {
                            var fi = new FileInfo(f);
                            freed += fi.Length;
                            fi.Delete();
                        }
                        catch
                        {
                            // SKIP LOCKED CACHE FILES IN USE BY ENGINE
                        }
                    }
                }
            }
            catch
            {
                // IGNORE DIRECTORY ENUMERATION ISSUES
            }
            PrivMsgTxt.Text = $"Caché liberada: {(freed / 1048576.0):0.0} MB";
        }

        private void OnResetAllClick(object sender, RoutedEventArgs e)
        {
            if (themeSvc == null) return;
            Window? owner = Window.GetWindow(this);
            bool ok = owner != null && M3Dialog.Confirm(
                owner,
                "Restablecer OrionCE",
                "¿Deseas restaurar todas las preferencias visuales y de navegación a sus valores predeterminados?",
                "Restablecer",
                "Cancelar");
            if (!ok) return;

            themeSvc.ResetAll(Application.Current, profId);
            Bind(themeSvc, profId, openUrl);
            PrivMsgTxt.Text = "Preferencias restablecidas correctamente.";
        }

        private void OnSearchChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isLoad || themeSvc == null || SearchBox.SelectedValue is not string id) return;
            themeSvc.SetSearch(id);
        }

        private void OnSearchSugClick(object sender, RoutedEventArgs e)
        {
            if (isLoad || themeSvc == null) return;
            themeSvc.Prefs.SugHist = SugHistChk.IsChecked == true;
            themeSvc.Prefs.SugBook = SugBookChk.IsChecked == true;
            themeSvc.Prefs.SugTabs = SugTabsChk.IsChecked == true;
            themeSvc.Save();
        }

        private void OnAdvClick(object sender, RoutedEventArgs e)
        {
            if (isLoad || themeSvc == null) return;
            themeSvc.Prefs.FormatJson = FmtJsonChk.IsChecked == true;
            themeSvc.Prefs.AllowCrx = AllowCrxChk.IsChecked == true;
            themeSvc.Prefs.AllowXpi = AllowXpiChk.IsChecked == true;
            themeSvc.Save();
        }

        private void RefreshKeys()
        {
            if (themeSvc == null) return;
            keyRows.Clear();
            foreach (KeyDef d in KeyBind.All)
            {
                string cur = capId == d.Id ? "Presiona teclas..." : themeSvc.GetKey(d.Id);
                keyRows.Add(new KeyRow(d.Id, d.Label, cur));
            }
        }

        private void OnCapKeyClick(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement el || el.DataContext is not KeyRow row) return;
            capId = row.Id;
            KeyStatTxt.Text = $"Presiona la nueva combinación para '{row.Label}' (ESC cancela)...";
            RefreshKeys();
            _ = Focus();
        }

        private void OnResetOneKeyClick(object sender, RoutedEventArgs e)
        {
            if (themeSvc == null || sender is not FrameworkElement el || el.DataContext is not KeyRow row) return;
            capId = null;
            string def = KeyBind.DefaultFor(row.Id);
            themeSvc.SetKey(row.Id, def);
            KeyStatTxt.Text = $"Atajo '{row.Label}' restaurado a {def}.";
            RefreshKeys();
        }

        private void OnResetKeysClick(object sender, RoutedEventArgs e)
        {
            if (themeSvc == null) return;
            capId = null;
            themeSvc.ResetKeys();
            KeyStatTxt.Text = "Todos los atajos fueron restaurados a sus valores predeterminados.";
            RefreshKeys();
        }

        private void OnSettingsKeyDown(object sender, KeyEventArgs e)
        {
            if (capId == null || themeSvc == null) return;
            Key k = e.Key == Key.System ? e.SystemKey : e.Key;
            e.Handled = true;

            if (k == Key.Escape)
            {
                capId = null;
                KeyStatTxt.Text = "Edición de atajo cancelada.";
                RefreshKeys();
                return;
            }

            string combo = KeyBind.Format(Keyboard.Modifiers, k);
            if (string.IsNullOrEmpty(combo)) return;

            themeSvc.SetKey(capId, combo);
            KeyStatTxt.Text = $"Atajo actualizado a {combo}.";
            capId = null;
            RefreshKeys();
        }

        private void OnChatModeChecked(object sender, RoutedEventArgs e)
        {
            if (isLoad || themeSvc == null || LocalChatPane == null) return;
            themeSvc.Prefs.Chat.Mode = LocalChatBtn.IsChecked == true ? ChatMode.Local : ChatMode.Api;
            ApplyChatModeUi();
            SaveChat();
        }

        private void ApplyChatModeUi()
        {
            bool isLoc = LocalChatBtn.IsChecked == true;
            LocalChatPane.Visibility = isLoc ? Visibility.Visible : Visibility.Collapsed;
            ApiChatPane.Visibility = isLoc ? Visibility.Collapsed : Visibility.Visible;
        }

        private void OnChatCfgChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!isLoad) SaveChat();
        }

        private void OnChatTextLostFocus(object sender, RoutedEventArgs e)
        {
            if (!isLoad) SaveChat();
        }

        private void SaveChat()
        {
            if (themeSvc == null) return;
            ChatCfg c = themeSvc.Prefs.Chat;
            c.Mode = LocalChatBtn.IsChecked == true ? ChatMode.Local : ChatMode.Api;
            if (LocalProvBox.SelectedItem is ComboBoxItem lp)
                c.LocalProv = (string)lp.Tag;
            c.Endpoint = EpBox.Text.Trim();
            c.LocalModel = LocalModBox.Text.Trim();
            if (ApiProvBox.SelectedItem is ComboBoxItem ap)
                c.ApiProv = (string)ap.Tag;
            c.ApiModel = ApiModBox.Text.Trim();
            c.ApiKey = KeyBox.Password.Trim();
            themeSvc.Save();
        }

        private void OnSyncProvChanged(object sender, SelectionChangedEventArgs e)
        {
            if (isLoad || themeSvc == null || SyncRemoteRow1 == null) return;
            int idx = Math.Clamp(SyncProvBox.SelectedIndex, 0, 2);
            themeSvc.Prefs.Sync.Provider = idx;

            if (idx == 1 && (SyncPortBox.Text == "3306" || string.IsNullOrWhiteSpace(SyncPortBox.Text)))
                SyncPortBox.Text = "5432";
            else if (idx == 2 && (SyncPortBox.Text == "5432" || string.IsNullOrWhiteSpace(SyncPortBox.Text)))
                SyncPortBox.Text = "3306";

            if (idx == 0 && string.IsNullOrWhiteSpace(SyncDbBox.Text))
                SyncDbBox.Text = SyncSvc.DefaultSqlitePath();

            ApplySyncProvUi();
            SaveSyncCfg();
        }

        private void ApplySyncProvUi()
        {
            bool remote = SyncProvBox.SelectedIndex > 0;
            Visibility vis = remote ? Visibility.Visible : Visibility.Collapsed;
            SyncRemoteRow1.Visibility = vis;
            SyncRemoteRow2.Visibility = vis;
            SyncRemoteRow3.Visibility = vis;
            SyncDbLbl.Text = remote ? "Base de datos" : "Archivo SQLite";
        }

        private void OnSyncTextLostFocus(object sender, RoutedEventArgs e)
        {
            if (!isLoad) SaveSyncCfg();
        }

        private void OnSyncSslClick(object sender, RoutedEventArgs e)
        {
            if (!isLoad) SaveSyncCfg();
        }

        private void SaveSyncCfg()
        {
            if (themeSvc == null) return;
            SyncCfg s = themeSvc.Prefs.Sync;
            s.Provider = Math.Clamp(SyncProvBox.SelectedIndex, 0, 2);
            s.Host = SyncHostBox.Text.Trim();
            s.Port = int.TryParse(SyncPortBox.Text.Trim(), out int p) ? p : (s.Provider == 2 ? 3306 : 5432);
            s.Database = SyncDbBox.Text.Trim();
            s.User = SyncUserBox.Text.Trim();
            s.UseSsl = SyncSslChk.IsChecked == true;
            s.Vault = string.IsNullOrWhiteSpace(SyncVaultBox.Text) ? "default" : SyncVaultBox.Text.Trim();
            s.ConnUrl = SyncUrlBox.Text.Trim();
            themeSvc.Save();
        }

        private void OnCopyAboutClick(object sender, RoutedEventArgs e)
        {
            string info = $"{AboutVerTxt.Text}{Environment.NewLine}{AboutEngTxt.Text}{Environment.NewLine}Data: {PortableEnv.DataDir}";
            Clipboard.SetText(info);
            AboutVerTxt.Text += " · Copiado";
        }

        private async void OnSyncTestClick(object sender, RoutedEventArgs e)
        {
            if (themeSvc == null) return;
            SaveSyncCfg();
            SetSyncBusy(true, "Probando conexión y verificando tabla orionce_sync_v1...");
            SyncRes res = await SyncSvc.TestAndInitAsync(themeSvc.Prefs.Sync, SyncPassBox.Password, ((App)Application.Current).ShutdownToken);
            SetSyncBusy(false, res.Msg, !res.Ok);
        }

        private async void OnSyncMergeClick(object sender, RoutedEventArgs e)
        {
            if (themeSvc == null) return;
            SaveSyncCfg();
            SetSyncBusy(true, "Sincronizando marcadores e historial (AES-256-GCM)...");
            SyncRes res = await SyncSvc.MergeAsync(themeSvc.Prefs.Sync, SyncPassBox.Password, SyncKeyBox.Password, profId, ((App)Application.Current).ShutdownToken);
            SetSyncBusy(false, res.Msg, !res.Ok);
        }

        private void SetSyncBusy(bool busy, string msg, bool isErr = false)
        {
            SyncTestBtn.IsEnabled = !busy;
            SyncRunBtn.IsEnabled = !busy;
            SyncStatTxt.Text = msg;
            SyncStatTxt.Foreground = (Brush)FindResource(isErr ? "Error" : "OnSurfaceVariant");
        }
    }
}

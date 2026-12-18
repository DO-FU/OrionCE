using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using OrionCE.Bridge;
using OrionCE.Core;
using OrionCE.Models;

namespace OrionCE.Services
{
    public sealed record ColorSwatch(
        string Id,
        string Name,
        string AccentHex,
        string HoverHex,
        string DarkBaseHex,
        string DarkChromeHex,
        string DarkCardHex,
        string DarkContHex,
        string DarkPillHex,
        string LightBaseHex,
        string LightChromeHex,
        string LightPillHex);

    public sealed class UiPrefs
    {
        public bool IsDark { get; set; } = true;
        public string ThemeMode { get; set; } = "dark";
        public string ColorId { get; set; } = "blue";
        public bool IsVert { get; set; } = true;
        public bool ShowBookBar { get; set; } = false;
        public string Font { get; set; } = "Roboto";
        public string WebStdFont { get; set; } = "Times New Roman";
        public string WebSerifFont { get; set; } = "Times New Roman";
        public string WebSansFont { get; set; } = "Arial";
        public string WebMonoFont { get; set; } = "Consolas";
        public string SearchId { get; set; } = "google";
        public string NewTabMode { get; set; } = "start";
        public string StartMode { get; set; } = "start";
        public string Homepage { get; set; } = "https://www.google.com";
        public string DlDir { get; set; } = string.Empty;
        public bool AskDlPath { get; set; } = false;
        public bool AutoClearDl { get; set; } = false;
        public string Lang { get; set; } = "es";
        public bool ConfirmQuit { get; set; } = false;
        public int SleepMins { get; set; } = 5;
        public bool BgPlayOn { get; set; } = true;
        public bool OpenNextToCur { get; set; } = true;
        public bool CloseWinLast { get; set; } = false;
        public bool ProtectPin { get; set; } = true;
        public bool ActNewLink { get; set; } = true;
        public bool RetLastTab { get; set; } = true;
        public bool CtrlZUndo { get; set; } = true;
        public bool CtrlNumTab { get; set; } = true;
        public bool ShowFav { get; set; } = true;
        public bool ShowFullUrl { get; set; } = true;
        public bool OpenBookNew { get; set; } = false;
        public bool KeepEscFull { get; set; } = false;
        public int TrackBlock { get; set; } = 1;
        public bool ShieldOn { get; set; } = true;
        public bool BlockPopups { get; set; } = true;
        public bool Block3pCook { get; set; } = false;
        public bool ClearOnExit { get; set; } = false;
        public bool ForceDarkWeb { get; set; } = false;
        public bool ShowTabPrev { get; set; } = true;
        public bool ShowTabMem { get; set; } = true;
        public bool TabGroupsOn { get; set; } = true;
        public int StripTrack { get; set; } = 1;
        public string CustomUa { get; set; } = string.Empty;
        public bool HttpsUp { get; set; } = true;
        public bool DisableHist { get; set; } = false;
        public bool JsOn { get; set; } = true;
        public bool HwAccel { get; set; } = true;
        public int IdmThreads { get; set; } = 8;
        public int MinFontPx { get; set; } = 0;
        public bool SugHist { get; set; } = true;
        public bool SugBook { get; set; } = true;
        public bool SugTabs { get; set; } = true;
        public bool OfferSavePwd { get; set; } = true;
        public bool OfferFillPwd { get; set; } = true;
        public bool FormatJson { get; set; } = true;
        public bool AllowCrx { get; set; } = true;
        public bool AllowXpi { get; set; } = true;
        public List<string> PinnedExts { get; set; } = new();
        public Dictionary<string, ExtPermCfg> ExtPerms { get; set; } = new();
        public Dictionary<string, string> Keys { get; set; } = new();
        public ChatCfg Chat { get; set; } = new();
        public SyncCfg Sync { get; set; } = new();
    }

    public sealed class ThemeSvc
    {
        public const string DefUa = "Mozilla/5.0 (Macintosh; Intel Mac OS X 14_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Safari/605.1.15";

        // EIGHT OPAQUE EDGE/M3 TONAL COLOR PALETTES
        public static IReadOnlyList<ColorSwatch> Swatches { get; } = new[]
        {
            new ColorSwatch("blue", "Azul", "#8AB4F8", "#0B1E3D", "#111318", "#171A21", "#1E222B", "#282D38", "#26344B", "#F5F7FA", "#FFFFFF", "#DBEAFE"),
            new ColorSwatch("purple", "Lavanda", "#C4B5FD", "#1F1240", "#13111A", "#191624", "#211D2E", "#2B263B", "#31274D", "#F6F4FA", "#FFFFFF", "#EDE9FE"),
            new ColorSwatch("emerald", "Esmeralda", "#6EE7B7", "#072A1E", "#0F1614", "#151F1C", "#1B2824", "#23332E", "#1B3B30", "#F3F8F6", "#FFFFFF", "#D1FAE5"),
            new ColorSwatch("amber", "Ámbar", "#FCD34D", "#2E1C05", "#17130E", "#201A13", "#292118", "#342A1F", "#42321B", "#FAF6F0", "#FFFFFF", "#FEF3C7"),
            new ColorSwatch("rose", "Rosa", "#F9A8D4", "#380E25", "#181115", "#21171D", "#2B1E25", "#362730", "#452338", "#FAF4F7", "#FFFFFF", "#FCE7F3"),
            new ColorSwatch("cyan", "Cian", "#67E8F9", "#072B33", "#0F1619", "#151F24", "#1B282E", "#23333A", "#1A3B45", "#F2F8FA", "#FFFFFF", "#CFFAFE"),
            new ColorSwatch("crimson", "Carmesí", "#FCA5A5", "#3B0D0D", "#181112", "#211718", "#2A1E20", "#352628", "#462326", "#FAF4F4", "#FFFFFF", "#FEE2E2"),
            new ColorSwatch("slate", "Pizarra", "#94A3B8", "#0F172A", "#131518", "#1A1C20", "#22252B", "#2C3038", "#2D3440", "#F4F6F8", "#FFFFFF", "#E2E8F0")
        };

        private readonly string cfgPath;

        public UiPrefs Prefs { get; private set; } = new();
        public event Action? Changed;

        public ThemeSvc()
        {
            cfgPath = Path.Combine(PortableEnv.DataDir, "orionce_ui.json");
            Load();
        }

        public static ColorSwatch FindSwatch(string? id)
        {
            foreach (ColorSwatch sw in Swatches)
            {
                if (string.Equals(sw.Id, id, StringComparison.OrdinalIgnoreCase))
                    return sw;
            }
            return Swatches[0];
        }

        public void Load()
        {
            try
            {
                if (File.Exists(cfgPath))
                {
                    string json = File.ReadAllText(cfgPath);
                    UiPrefs? loaded = JsonSerializer.Deserialize<UiPrefs>(json);
                    if (loaded != null) Prefs = loaded;
                    Prefs.Chat.ApiKey = DpapiUtil.Unprotect(Prefs.Chat.ApiKey);
                    Prefs.Sync.ConnUrl = DpapiUtil.Unprotect(Prefs.Sync.ConnUrl);
                }
            }
            catch
            {
                // FALL BACK TO DEFAULT PORTABLE PREFERENCES
                Prefs = new UiPrefs();
            }
        }

        public void ApplyDownloads(long profileId)
        {
            if (profileId <= 0) return;
            string path = Directory.Exists(Prefs.DlDir) ? Prefs.DlDir : OrionCE.Core.PortableEnv.DownDir;
            NativeApi.SetSetting(profileId, "settings::general::file_download_custom_path", "settings::general",
                "file_download_custom_path", "text", path, "");
            NativeApi.SetSetting(profileId, "settings::general::file_download_location", "settings::general",
                "file_download_location", "integer", Prefs.AskDlPath ? "2" : "3", "2");
        }

        public void Save()
        {
            string rawKey = Prefs.Chat.ApiKey;
            string rawUrl = Prefs.Sync.ConnUrl;
            try
            {
                // ENCRYPT SENSITIVE FIELDS WITH DPAPI BEFORE WRITING DISK JSON
                Prefs.Chat.ApiKey = DpapiUtil.Protect(rawKey);
                Prefs.Sync.ConnUrl = DpapiUtil.Protect(rawUrl);
                string json = JsonSerializer.Serialize(Prefs, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(cfgPath, json);
            }
            catch
            {
                // IGNORE TRANSIENT IO ERRORS ON SHUTDOWN
            }
            finally
            {
                Prefs.Chat.ApiKey = rawKey;
                Prefs.Sync.ConnUrl = rawUrl;
            }
        }

        public bool ResolveDark()
        {
            if (string.Equals(Prefs.ThemeMode, "light", StringComparison.OrdinalIgnoreCase))
                return false;
            if (string.Equals(Prefs.ThemeMode, "dark", StringComparison.OrdinalIgnoreCase))
                return true;

            try
            {
                object? val = Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme",
                    0);
                if (val is int num) return num == 0;
            }
            catch
            {
                // FALL BACK TO STORED THEME PREFERENCE
            }
            return Prefs.IsDark;
        }

        public void Apply(Application app, long profId = 0)
        {
            bool isDark = ResolveDark();
            Prefs.IsDark = isDark;

            // SWAP M3 COLOR DICTIONARY WITHOUT LEAVING STALE RESOURCES
            for (int i = app.Resources.MergedDictionaries.Count - 1; i >= 0; i--)
            {
                Uri? src = app.Resources.MergedDictionaries[i].Source;
                if (src != null && (src.OriginalString.Contains("Colors.Dark.xaml", StringComparison.OrdinalIgnoreCase)
                    || src.OriginalString.Contains("Colors.Light.xaml", StringComparison.OrdinalIgnoreCase)))
                {
                    app.Resources.MergedDictionaries.RemoveAt(i);
                }
            }

            string uriStr = isDark ? "Themes/Colors.Dark.xaml" : "Themes/Colors.Light.xaml";
            app.Resources.MergedDictionaries.Insert(0, new ResourceDictionary { Source = new Uri(uriStr, UriKind.Relative) });

            ApplyPalette(app, isDark);
            ApplyFont(app, Prefs.Font, profId);
            ApplyWebFonts();
            ApplyNativePrivacy(profId);
            Changed?.Invoke();
        }

        private void ApplyPalette(Application app, bool isDark)
        {
            ColorSwatch sw = FindSwatch(Prefs.ColorId);

            if (isDark)
            {
                SetBrush(app, "Primary", sw.AccentHex);
                SetBrush(app, "OnPrimary", sw.HoverHex);
                SetBrush(app, "SecondaryContainer", sw.DarkPillHex);
                SetBrush(app, "OnSecondaryContainer", "#E6ECF8");
                SetBrush(app, "Surface", sw.DarkBaseHex);
                SetBrush(app, "SurfaceContainerLow", sw.DarkChromeHex);
                SetBrush(app, "SurfaceContainer", sw.DarkCardHex);
                SetBrush(app, "SurfaceContainerHigh", sw.DarkContHex);
                SetBrush(app, "OnSurface", "#F0F2F7");
                SetBrush(app, "OnSurfaceVariant", "#B8C0D0");
                SetBrush(app, "Outline", "#5B6378");
                SetBrush(app, "OutlineVariant", "#363C4A");
            }
            else
            {
                string lightPri = sw.Id switch
                {
                    "purple" => "#6D28D9",
                    "emerald" => "#059669",
                    "amber" => "#B45309",
                    "rose" => "#BE185D",
                    "cyan" => "#0E7490",
                    "crimson" => "#B91C1C",
                    "slate" => "#475569",
                    _ => "#2563EB"
                };
                SetBrush(app, "Primary", lightPri);
                SetBrush(app, "OnPrimary", "#FFFFFF");
                SetBrush(app, "SecondaryContainer", sw.LightPillHex);
                SetBrush(app, "OnSecondaryContainer", "#111827");
                SetBrush(app, "Surface", sw.LightBaseHex);
                SetBrush(app, "SurfaceContainerLow", sw.LightChromeHex);
                SetBrush(app, "SurfaceContainer", "#EEF1F6");
                SetBrush(app, "SurfaceContainerHigh", "#E3E8F0");
                SetBrush(app, "OnSurface", "#161920");
                SetBrush(app, "OnSurfaceVariant", "#525B6B");
                SetBrush(app, "Outline", "#7B8496");
                SetBrush(app, "OutlineVariant", "#D4DAE4");
            }
        }

        private static void SetBrush(Application app, string key, string hex)
        {
            var col = (Color)ColorConverter.ConvertFromString(hex);
            var brush = new SolidColorBrush(col);
            brush.Freeze();
            app.Resources[key] = brush;
        }

        public void ApplyFont(Application app, string family, long profId = 0)
        {
            // USE EMBEDDED ROBOTO URI OR INSTALLED WINDOWS SYSTEM FONT FAMILY
            Prefs.Font = string.IsNullOrWhiteSpace(family) ? "Roboto" : family;
            FontFamily ff = string.Equals(Prefs.Font, "Roboto", StringComparison.OrdinalIgnoreCase)
                ? new FontFamily(new Uri("pack://application:,,,/Resources/Fonts/"), "./#Roboto")
                : new FontFamily(Prefs.Font);

            app.Resources["UiFont"] = ff;
            if (app.MainWindow != null)
                app.MainWindow.FontFamily = ff;

            Save();
            Changed?.Invoke();
        }

        public void ApplyWebFonts()
        {
            string std = string.IsNullOrWhiteSpace(Prefs.WebStdFont) ? "Times New Roman" : Prefs.WebStdFont;
            string srf = string.IsNullOrWhiteSpace(Prefs.WebSerifFont) ? "Times New Roman" : Prefs.WebSerifFont;
            string sns = string.IsNullOrWhiteSpace(Prefs.WebSansFont) ? "Arial" : Prefs.WebSansFont;
            string fxd = string.IsNullOrWhiteSpace(Prefs.WebMonoFont) ? "Consolas" : Prefs.WebMonoFont;
            NativeApi.SetWebFonts(std, srf, sns, fxd);
        }

        public void ApplyNativePrivacy(long profId)
        {
            NativeApi.SetUseDarkAppearance(Prefs.IsDark);
            NativeApi.SetJavaScriptEnabled(Prefs.JsOn ? 1 : 0);
            NativeApi.SetMinimumFontSize(Prefs.MinFontPx);
            if (profId <= 0) return;

            ApplyDownloads(profId);
            // ENABLE BUILT-IN CONTENT BLOCKERS AND TRACKING PREVENTION IN WEBKIT BACKEND
            string blkVal = Prefs.TrackBlock > 0 ? "1" : "0";
            NativeApi.SetSetting(
                profId,
                "settings::websites::content_blockers_setting_for_all_websites",
                "settings::websites",
                "content_blockers_setting_for_all_websites",
                "integer",
                Prefs.TrackBlock == 0 ? "0" : "1",
                "1");
            NativeApi.SetSetting(
                profId,
                "settings::websites::tracking_prevention_setting_for_all_websites",
                "settings::websites",
                "tracking_prevention_setting_for_all_websites",
                "integer",
                Prefs.TrackBlock.ToString(),
                "1");
            NativeApi.SetSetting(
                profId,
                "settings::privacy::remove_trackers_from_urls_mode",
                "settings::privacy",
                "remove_trackers_from_urls_mode",
                "integer",
                Prefs.TrackBlock == 2 ? "2" : blkVal,
                "1");
            NativeApi.SetSetting(
                profId,
                "settings::browsing::automatic_https_upgrade",
                "settings::browsing",
                "automatic_https_upgrade",
                "boolean",
                Prefs.HttpsUp ? "1" : "0",
                "1");
            NativeApi.SetSetting(
                profId,
                "settings::privacy::disable_history",
                "settings::privacy",
                "disable_history",
                "boolean",
                Prefs.DisableHist ? "1" : "0",
                "0");
        }

        public void SetThemeMode(Application app, string mode, long profId = 0)
        {
            Prefs.ThemeMode = mode;
            Apply(app, profId);
            Save();
        }

        public void ToggleDarkLight(Application app, long profId = 0)
        {
            Prefs.ThemeMode = ResolveDark() ? "light" : "dark";
            Apply(app, profId);
            Save();
        }

        public void SetColorId(Application app, string colorId, long profId = 0)
        {
            Prefs.ColorId = colorId;
            Apply(app, profId);
            Save();
        }

        public void SetVert(bool isVert)
        {
            Prefs.IsVert = isVert;
            Save();
            Changed?.Invoke();
        }

        public void SetShowBookBar(bool show)
        {
            Prefs.ShowBookBar = show;
            Save();
            Changed?.Invoke();
        }

        public void SetSearch(string searchId)
        {
            Prefs.SearchId = searchId;
            Save();
            Changed?.Invoke();
        }

        public void SetPrivacy(bool jsOn, int minFontPx, int trackBlk, bool httpsUp, bool noHist, long profId)
        {
            Prefs.JsOn = jsOn;
            Prefs.MinFontPx = minFontPx;
            Prefs.TrackBlock = trackBlk;
            Prefs.HttpsUp = httpsUp;
            Prefs.DisableHist = noHist;
            ApplyNativePrivacy(profId);
            Save();
            Changed?.Invoke();
        }

        public void NotifyChanged() => Changed?.Invoke();

        public string EffectiveUa() => string.IsNullOrWhiteSpace(Prefs.CustomUa) ? string.Empty : Prefs.CustomUa.Trim();

        public string GetKey(string id)
        {
            return Prefs.Keys.TryGetValue(id, out string? v) && !string.IsNullOrWhiteSpace(v)
                ? v
                : KeyBind.DefaultFor(id);
        }

        public void SetKey(string id, string combo)
        {
            Prefs.Keys[id] = combo;
            Save();
        }

        public void ResetKeys()
        {
            Prefs.Keys.Clear();
            Save();
        }

        public void ResetAll(Application app, long profId)
        {
            Prefs = new UiPrefs();
            NativeApi.SetDefaultUserAgent(EffectiveUa());
            Apply(app, profId);
            ApplyWebFonts();
            Save();
        }
    }
}

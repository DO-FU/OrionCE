using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using OrionCE.Models;
using OrionCE.Services;

namespace OrionCE.Views
{
    public partial class ExtMgrView : UserControl
    {
        private ExtSvc? extSvc;
        private ExtItem? curItem;
        private Action<string>? openUrl;
        private bool detLoad;

        public ExtMgrView()
        {
            InitializeComponent();
        }

        public void Bind(ExtSvc svc, Action<string>? onOpenUrl = null)
        {
            extSvc = svc;
            openUrl = onOpenUrl;
            CatalogList.ItemsSource = svc.Catalog;
            InstList.ItemsSource = svc.Installed;
        }

        public void ShowList()
        {
            curItem = null;
            DetailPane.Visibility = Visibility.Collapsed;
            ListPane.Visibility = Visibility.Visible;
        }

        public void ShowDetails(ExtItem item)
        {
            detLoad = true;
            curItem = item;

            DetHeadTxt.Text = $"Extensiones instaladas / {item.Name}";
            DetNameTxt.Text = item.Name;
            DetMetaTxt.Text = $"Tamaño: {item.SizeText}   ·   Versión: {item.Version}   ·   {item.TypeLabel}";
            DetShortTxt.Text = item.ShortTag;
            DetFallback.Visibility = item.HasIconBmp ? Visibility.Collapsed : Visibility.Visible;
            DetIconImg.Source = item.IconBmp;
            DetIconImg.Visibility = item.HasIconBmp ? Visibility.Visible : Visibility.Collapsed;
            DetDescTxt.Text = string.IsNullOrWhiteSpace(item.Summary)
                ? "Extensión Firefox (.xpi) instalada en tu perfil portable."
                : item.Summary;
            DetEnChk.IsChecked = item.IsEnabled;

            var pRows = new List<string>();
            if (item.Permissions.Count == 0)
            {
                pRows.Add("• Sin permisos especiales declarados en manifest.json");
            }
            else
            {
                foreach (string p in item.Permissions)
                    pRows.Add($"• {TranslatePerm(p)}");
            }
            DetPermList.ItemsSource = pRows;

            DetSiteBox.SelectedIndex = item.SiteAccess switch
            {
                "click" => 1,
                "custom" => 2,
                _ => 0
            };
            DetUsrChk.IsChecked = item.AllowUserScripts;
            DetPrivChk.IsChecked = item.AllowPrivate;
            DetFileChk.IsChecked = item.AllowFileUrls;
            DetOptBtn.IsEnabled = item.IsEnabled;
            DetOptBtn.Visibility = item.HasOptions ? Visibility.Visible : Visibility.Collapsed;

            ListPane.Visibility = Visibility.Collapsed;
            DetailPane.Visibility = Visibility.Visible;
            detLoad = false;
        }

        private static string TranslatePerm(string raw)
        {
            return raw switch
            {
                "declarativeNetRequest" or "declarativeNetRequestWithHostAccess" => "Bloquear contenido de cualquier página (declarativeNetRequest)",
                "webRequest" or "webRequestBlocking" => "Interceptar y filtrar peticiones de red (webRequest)",
                "storage" => "Almacenar configuración y filtros localmente (storage)",
                "tabs" or "activeTab" => "Leer información básica de las pestañas activas",
                "scripting" => "Inyectar scripts en las páginas web (scripting)",
                "<all_urls>" => "Acceso a datos en todos los sitios web (<all_urls>)",
                _ => raw
            };
        }

        private void OnDetailsClick(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement el && el.DataContext is ExtItem item)
                ShowDetails(item);
        }

        private void OnBackToListClick(object sender, RoutedEventArgs e) => ShowList();

        private void OnDetEnableClick(object sender, RoutedEventArgs e)
        {
            if (detLoad || extSvc == null || curItem == null) return;
            extSvc.ToggleEnabled(curItem, DetEnChk.IsChecked == true);
            DetOptBtn.IsEnabled = curItem.IsEnabled;
        }

        private void OnDetPermChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!detLoad) SaveCurPerms();
        }

        private void OnDetPermClick(object sender, RoutedEventArgs e)
        {
            if (!detLoad) SaveCurPerms();
        }

        private void SaveCurPerms()
        {
            if (extSvc == null || curItem == null) return;
            if (DetSiteBox.SelectedItem is ComboBoxItem cbi)
                curItem.SiteAccess = (string)cbi.Tag;
            curItem.AllowUserScripts = DetUsrChk.IsChecked == true;
            curItem.AllowPrivate = DetPrivChk.IsChecked == true;
            curItem.AllowFileUrls = DetFileChk.IsChecked == true;
            extSvc.SaveExtPerms(curItem);
        }

        private void OnDetOptionsClick(object sender, RoutedEventArgs e)
        {
            if (curItem == null || !curItem.IsEnabled || !curItem.HasOptions) return;
            openUrl?.Invoke(curItem.OptionsUrl);
        }

        private void OnDetRemoveClick(object sender, RoutedEventArgs e)
        {
            if (extSvc == null || curItem == null) return;
            extSvc.Uninstall(curItem);
            ShowList();
        }

        private async void OnSearchClick(object sender, RoutedEventArgs e)
        {
            await RunSearchAsync();
        }

        private async void OnQueryKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
                await RunSearchAsync();
        }

        private async System.Threading.Tasks.Task RunSearchAsync()
        {
            if (extSvc == null) return;
            SetInfo("Buscando en Mozilla Add-ons...", false);
            try
            {
                await extSvc.SearchMozillaAsync(QueryBox.Text, Dispatcher);
                SetInfo($"Resultados encontrados: {extSvc.Catalog.Count}", false);
            }
            catch
            {
                SetInfo("No se pudo consultar Mozilla Add-ons (verifica tu conexión).", true);
            }
        }

        private async void OnInstallCatalogClick(object sender, RoutedEventArgs e)
        {
            if (extSvc == null || sender is not FrameworkElement el || el.DataContext is not ExtItem item) return;
            SetInfo($"Descargando e instalando {item.Name}...", false);
            string id = await extSvc.InstallFromCatalogAsync(item, Dispatcher);
            if (string.IsNullOrEmpty(id))
                SetInfo($"Error al instalar {item.Name}. Revisa Data\\startup.log.", true);
            else
                SetInfo($"{item.Name} instalada correctamente ({id}).", false);
        }

        private async void OnInstallCwsClick(object sender, RoutedEventArgs e)
        {
            if (extSvc == null || string.IsNullOrWhiteSpace(CwsBox.Text)) return;
            SetInfo("Descargando paquete .crx desde Chrome Web Store...", false);
            string id = await extSvc.InstallFromChromeStoreAsync(CwsBox.Text, Dispatcher);
            if (string.IsNullOrEmpty(id))
                SetInfo("No se pudo descargar o instalar el paquete .crx (verifica el ID/enlace).", true);
            else
                SetInfo($"Extensión Chromium (.crx) instalada correctamente ({id}).", false);
        }

        private async void OnInstallLocalClick(object sender, RoutedEventArgs e)
        {
            if (extSvc == null) return;
            var dlg = new OpenFileDialog
            {
                Title = "Seleccionar extensión Firefox / Chromium",
                Filter = "Extensiones Firefox / Chromium (*.xpi;*.crx;*.zip)|*.xpi;*.crx;*.zip|Todos (*.*)|*.*"
            };
            if (dlg.ShowDialog() == true)
            {
                string id = await extSvc.InstallLocalXpiAsync(dlg.FileName);
                if (string.IsNullOrEmpty(id))
                    SetInfo("No se pudo instalar el paquete de extensión.", true);
                else
                    SetInfo($"Extensión local instalada ({id}).", false);
            }
        }

        private void OnToggleExtClick(object sender, RoutedEventArgs e)
        {
            if (extSvc == null || sender is not CheckBox cb || cb.DataContext is not ExtItem item) return;
            extSvc.ToggleEnabled(item, cb.IsChecked == true);
        }

        private void OnRemoveExtClick(object sender, RoutedEventArgs e)
        {
            if (extSvc == null || sender is not FrameworkElement el || el.DataContext is not ExtItem item) return;
            extSvc.Uninstall(item);
        }

        private void SetInfo(string msg, bool isErr)
        {
            StatusTxt.Text = msg;
            StatusCard.Background = (Brush)FindResource(isErr ? "Error" : "SecondaryContainer");
            StatusTxt.Foreground = (Brush)FindResource(isErr ? "OnError" : "OnSecondaryContainer");
        }
    }
}

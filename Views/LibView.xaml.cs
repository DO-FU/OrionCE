using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using OrionCE.Bridge;
using OrionCE.Services;

namespace OrionCE.Views
{
    public sealed class LibRow : INotifyPropertyChanged
    {
        private bool sel;
        public long Id { get; init; }
        public string Title { get; init; } = string.Empty;
        public string Sub { get; init; } = string.Empty;
        public string Url { get; init; } = string.Empty;
        public bool IsDir { get; init; }
        public string Icon { get; init; } = string.Empty;
        public string OpenText { get; init; } = "Abrir";
        public bool IsSel
        {
            get => sel;
            set { if (sel != value) { sel = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSel))); } }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public partial class LibView : UserControl
    {
        private const int HistPage = 1500;
        private readonly ObservableCollection<LibRow> rows = new();
        private TabSvc? tabSvc;
        private bool isBook;
        private long curDir;
        private int histCap = HistPage;

        public LibView()
        {
            InitializeComponent();
            ItemList.ItemsSource = rows;
        }

        public void Bind(TabSvc svc, bool bookmarks)
        {
            tabSvc = svc;
            isBook = bookmarks;
            curDir = 0;
            histCap = HistPage;

            HeadTxt.Text = bookmarks ? "Marcadores" : "Historial";
            SubTxt.Text = bookmarks
                ? "Sitios y carpetas guardados en tu perfil"
                : "Páginas visitadas recientemente";
            ActionBtn.Content = bookmarks ? "Borrar todo" : "Limpiar historial";
            ActionBtn.Visibility = Visibility.Visible;
            ImpHtmlBtn.Visibility = bookmarks ? Visibility.Visible : Visibility.Collapsed;
            ExpHtmlBtn.Visibility = bookmarks ? Visibility.Visible : Visibility.Collapsed;

            Refresh();
        }

        private void Refresh()
        {
            if (tabSvc == null) return;
            rows.Clear();
            string q = SearchBox.Text.Trim();
            string webIco = (string)Application.Current.Resources["IcoWeb"];
            string dirIco = (string)Application.Current.Resources["IcoTabs"];

            if (isBook)
            {
                var dirs = NativeApi.ReadBookmarkFolders(tabSvc.ProfileId);
                var bms = NativeApi.ReadBookmarksWithFolders(tabSvc.ProfileId);
                var dirMap = new Dictionary<long, (string Name, long Parent)>();
                foreach (var d in dirs) dirMap[d.Id] = (d.Name, d.ParentId);
                if (curDir != 0 && !dirMap.ContainsKey(curDir)) curDir = 0;

                DirBar.Visibility = curDir != 0 && string.IsNullOrEmpty(q) ? Visibility.Visible : Visibility.Collapsed;
                if (curDir != 0) DirPathTxt.Text = FormatDirPath(curDir, dirMap);

                if (string.IsNullOrEmpty(q))
                {
                    foreach (var d in dirs)
                    {
                        if (d.ParentId != curDir) continue;
                        int childCnt = 0;
                        foreach (var b in bms) if (b.FolderId == d.Id) childCnt++;
                        foreach (var sd in dirs) if (sd.ParentId == d.Id) childCnt++;
                        if (d.IsInternal && childCnt == 0) continue;
                        string name = string.IsNullOrWhiteSpace(d.Name) ? "Carpeta" : d.Name;
                        string cntTxt = childCnt == 1 ? "1 elemento" : $"{childCnt} elementos";
                        rows.Add(new LibRow { Id = d.Id, Title = name, Sub = cntTxt, IsDir = true, Icon = dirIco, OpenText = "Entrar" });
                    }
                    foreach (var b in bms)
                    {
                        if (b.FolderId != curDir) continue;
                        rows.Add(new LibRow { Id = b.Id, Title = string.IsNullOrEmpty(b.Name) ? b.Url : b.Name, Sub = b.Url, Url = b.Url, Icon = webIco });
                    }
                }
                else
                {
                    foreach (var d in dirs)
                    {
                        if (!d.Name.Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
                        rows.Add(new LibRow { Id = d.Id, Title = d.Name, Sub = $"Carpeta · {FormatDirPath(d.Id, dirMap)}", IsDir = true, Icon = dirIco, OpenText = "Entrar" });
                    }
                    foreach (var b in bms)
                    {
                        if (!Matches(q, b.Name, b.Url)) continue;
                        string path = b.FolderId != 0 ? FormatDirPath(b.FolderId, dirMap) : string.Empty;
                        rows.Add(new LibRow { Id = b.Id, Title = string.IsNullOrEmpty(b.Name) ? b.Url : b.Name, Sub = string.IsNullOrEmpty(path) ? b.Url : $"{path} · {b.Url}", Url = b.Url, Icon = webIco });
                    }
                }
                MoreBtn.Visibility = Visibility.Collapsed;
            }
            else
            {
                DirBar.Visibility = Visibility.Collapsed;
                var hist = NativeApi.ReadHistory(tabSvc.ProfileId);
                int shown = 0;
                foreach (var h in hist)
                {
                    if (!Matches(q, h.Title, h.Url)) continue;
                    if (shown++ >= histCap) break;
                    rows.Add(new LibRow { Id = h.Id, Title = string.IsNullOrEmpty(h.Title) ? h.Url : h.Title, Sub = h.Url, Url = h.Url, Icon = webIco });
                }
                int total = 0;
                foreach (var h in hist) if (Matches(q, h.Title, h.Url)) total++;
                MoreBtn.Visibility = total > shown ? Visibility.Visible : Visibility.Collapsed;
                MoreBtn.Content = $"Mostrar más ({total - shown})";
            }
            UpdateSelState();
        }

        private static string FormatDirPath(long dirId, Dictionary<long, (string Name, long Parent)> map)
        {
            var segs = new List<string>();
            long cur = dirId;
            int hops = 0;
            while (cur != 0 && hops++ < 32 && map.TryGetValue(cur, out var info))
            {
                if (!string.IsNullOrWhiteSpace(info.Name)) segs.Add(info.Name);
                cur = info.Parent;
            }
            segs.Reverse();
            return string.Join(" / ", segs);
        }

        private void OnDirUpClick(object sender, RoutedEventArgs e)
        {
            if (tabSvc == null || curDir == 0) return;
            foreach (var d in NativeApi.ReadBookmarkFolders(tabSvc.ProfileId))
            {
                if (d.Id == curDir)
                {
                    curDir = d.ParentId;
                    Refresh();
                    return;
                }
            }
            curDir = 0;
            Refresh();
        }

        private static bool Matches(string q, string title, string url)
        {
            if (string.IsNullOrEmpty(q)) return true;
            return title.Contains(q, StringComparison.OrdinalIgnoreCase)
                || url.Contains(q, StringComparison.OrdinalIgnoreCase);
        }

        private void OnFilterChanged(object sender, TextChangedEventArgs e)
        {
            histCap = HistPage;
            Refresh();
        }

        private void OnMoreClick(object sender, RoutedEventArgs e)
        {
            histCap += HistPage;
            Refresh();
        }

        private void OnRowSelClick(object sender, RoutedEventArgs e) => UpdateSelState();

        private int SelCount()
        {
            int n = 0;
            foreach (var r in rows) if (r.IsSel) n++;
            return n;
        }

        private void UpdateSelState()
        {
            int n = SelCount();
            DelSelBtn.IsEnabled = n > 0;
            DelSelBtn.Content = n > 0 ? $"Eliminar seleccionados ({n})" : "Eliminar seleccionados";
            SelAllBtn.Content = rows.Count > 0 && n == rows.Count ? "Quitar selección" : "Seleccionar todo";
        }

        private void OnSelectAllClick(object sender, RoutedEventArgs e)
        {
            bool all = rows.Count > 0 && SelCount() == rows.Count;
            foreach (var r in rows) r.IsSel = !all;
            UpdateSelState();
        }

        private void OnDeleteSelectedClick(object sender, RoutedEventArgs e)
        {
            if (tabSvc == null) return;
            var picked = new List<LibRow>();
            foreach (var r in rows) if (r.IsSel) picked.Add(r);
            if (picked.Count == 0) return;
            if (picked.Count > 3 &&
                MessageBox.Show($"¿Eliminar {picked.Count} elementos seleccionados?", "OrionCE", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
                return;

            if (isBook)
            {
                foreach (var r in picked)
                {
                    if (r.IsDir) NativeApi.DeleteBookmarkFolder(r.Id);
                    else NativeApi.DeleteBookmark(r.Id);
                }
            }
            else
            {
                var histIds = new List<long>();
                foreach (var r in picked) histIds.Add(r.Id);
                NativeApi.DeleteHistoryEntries(histIds.ToArray(), histIds.Count);
            }
            Refresh();
        }

        private void OnActionClick(object sender, RoutedEventArgs e)
        {
            if (tabSvc == null || isBook) return;
            if (rows.Count > 0 && MessageBox.Show("¿Borrar todo el historial?", "OrionCE", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            NativeApi.ClearHistory(tabSvc.ProfileId);
            Refresh();
        }

        private async void OnImpHtmlClick(object sender, RoutedEventArgs e)
        {
            if (tabSvc == null || !isBook) return;
            var dlg = new OpenFileDialog
            {
                Title = "Importar marcadores HTML",
                Filter = "Marcadores HTML (*.html;*.htm)|*.html;*.htm|Todos (*.*)|*.*"
            };
            if (dlg.ShowDialog() != true) return;
            ImportRes res = await ImportSvc.ImportBookmarksHtmlAsync(dlg.FileName, tabSvc.ProfileId);
            SubTxt.Text = res.Msg;
            Refresh();
        }

        private void OnExpHtmlClick(object sender, RoutedEventArgs e)
        {
            if (tabSvc == null || !isBook) return;
            var dlg = new SaveFileDialog
            {
                Title = "Exportar marcadores HTML",
                FileName = "marcadores_orionce.html",
                Filter = "Marcadores HTML (*.html)|*.html"
            };
            if (dlg.ShowDialog() != true) return;
            (bool _, string msg) = ImportSvc.ExportBookmarksHtml(tabSvc.ProfileId, dlg.FileName);
            SubTxt.Text = msg;
        }

        private void OnOpenItemClick(object sender, RoutedEventArgs e)
        {
            if (tabSvc == null || sender is not FrameworkElement el || el.DataContext is not LibRow row) return;
            if (row.IsDir)
            {
                curDir = row.Id;
                SearchBox.Text = string.Empty;
                Refresh();
                return;
            }
            if (isBook && Application.Current is App app && app.ThemeSvc.Prefs.OpenBookNew)
                _ = tabSvc.NewTab(row.Url, true);
            else
                tabSvc.Navigate(row.Url);
        }

        private void OnDelItemClick(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement el || el.DataContext is not LibRow row) return;
            if (isBook)
            {
                if (row.IsDir) NativeApi.DeleteBookmarkFolder(row.Id);
                else NativeApi.DeleteBookmark(row.Id);
            }
            else
            {
                NativeApi.DeleteHistoryEntries(new[] { row.Id }, 1);
            }
            Refresh();
        }
    }
}

using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OrionCE.Core;
using OrionCE.Models;
using OrionCE.Services;

namespace OrionCE.Views
{
    public partial class DownView : UserControl
    {
        private readonly ObservableCollection<DownItem> viewItems = new();
        private DownSvc? downSvc;
        private ThemeSvc? themeSvc;
        private string activeCat = "all";

        public DownView()
        {
            InitializeComponent();
            DlList.ItemsSource = viewItems;
        }

        public void Bind(DownSvc? svc, ThemeSvc theme)
        {
            if (downSvc != null)
                downSvc.Items.CollectionChanged -= OnSrcChanged;

            downSvc = svc;
            themeSvc = theme;
            if (downSvc != null)
                downSvc.Items.CollectionChanged += OnSrcChanged;

            Refresh();
        }

        private void OnSrcChanged(object? sender, NotifyCollectionChangedEventArgs e) => Refresh();

        private void Refresh()
        {
            if (downSvc == null) return;
            viewItems.Clear();
            string q = FilterBox.Text.Trim();

            foreach (DownItem item in downSvc.Items)
            {
                bool catOk = activeCat == "all" || string.Equals(item.Category, activeCat, StringComparison.OrdinalIgnoreCase);
                bool qOk = string.IsNullOrEmpty(q) || item.Name.Contains(q, StringComparison.OrdinalIgnoreCase);
                if (catOk && qOk)
                    viewItems.Add(item);
            }
        }

        private void OnCatChecked(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement el && el.Tag is string cat && CatTitleTxt != null)
            {
                activeCat = cat;
                CatTitleTxt.Text = cat == "all" ? "Todos los archivos" : cat;
                Refresh();
            }
        }

        private void OnFilterChanged(object sender, TextChangedEventArgs e) => Refresh();

        private void OnClearClick(object sender, RoutedEventArgs e) => downSvc?.ClearCompleted();

        private void OnOpenFolderClick(object sender, RoutedEventArgs e) =>
            _ = Process.Start(new ProcessStartInfo(PortableEnv.DownDir) { UseShellExecute = true });

        private void OnIdmUrlKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) StartIdm();
        }

        private void OnStartIdmClick(object sender, RoutedEventArgs e) => StartIdm();

        private void StartIdm()
        {
            if (downSvc == null || themeSvc == null) return;
            string url = IdmUrlBox.Text.Trim();
            if (string.IsNullOrEmpty(url)) return;
            IdmUrlBox.Text = string.Empty;
            _ = downSvc.StartAcceleratedAsync(url, themeSvc.Prefs.IdmThreads);
        }

        private void OnCancelClick(object sender, RoutedEventArgs e)
        {
            if (downSvc != null && sender is FrameworkElement el && el.DataContext is DownItem item)
                downSvc.CancelOrPause(item, false);
        }

        private void OnOpenFileClick(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement el && el.DataContext is DownItem item)
                DownSvc.OpenFile(item);
        }

        private void OnOpenFolderItemClick(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement el && el.DataContext is DownItem item)
                DownSvc.OpenContainingFolder(item);
        }

        private void OnDeleteFileClick(object sender, RoutedEventArgs e)
        {
            if (downSvc != null && sender is FrameworkElement el && el.DataContext is DownItem item)
                downSvc.DeleteFile(item);
        }

        private void OnRemoveClick(object sender, RoutedEventArgs e)
        {
            if (downSvc != null && sender is FrameworkElement el && el.DataContext is DownItem item)
                downSvc.RemoveItem(item);
        }
    }
}

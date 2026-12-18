using System;
using System.Windows;
using System.Windows.Input;
using OrionCE.Bridge;
using OrionCE.Controls;

namespace OrionCE.Views
{
    public partial class PopupWin : Window
    {
        private readonly Action<string>? onTab;
        private readonly Action<string>? onIdm;
        private WebViewHost? host;
        private string popUrl;

        public WebSurface Surface => PopSurf;

        public PopupWin(
            int width,
            int height,
            string url = "",
            Action<string>? openInTab = null,
            Action<string>? dlIdm = null)
        {
            InitializeComponent();
            Width = width;
            Height = height;
            popUrl = url;
            onTab = openInTab;
            onIdm = dlIdm;
            UrlTxt.Text = string.IsNullOrWhiteSpace(url) ? "OrionCE" : url;
            TabBtn.Visibility = openInTab != null ? Visibility.Visible : Visibility.Collapsed;
            IdmBtn.Visibility = dlIdm != null ? Visibility.Visible : Visibility.Collapsed;
            Closed += OnPopClosed;
        }

        public void BindHost(WebViewHost popHost)
        {
            host = popHost;
        }

        public void AttachView(IntPtr viewHwnd)
        {
            host?.AttachPopup(viewHwnd);
            PopSurf.Attach(viewHwnd);
            PopSurf.Show(viewHwnd);
        }

        public void SetUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            popUrl = url;
            UrlTxt.Text = url;
        }

        private void OnTitleDrag(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            if (e.ClickCount == 2) OnMaxClick(sender, e);
            else if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        }

        private void OnBackClick(object sender, RoutedEventArgs e)
        {
            if (PopSurf.VisibleHwnd != IntPtr.Zero) NativeApi.Backward(PopSurf.VisibleHwnd);
        }

        private void OnFwdClick(object sender, RoutedEventArgs e)
        {
            if (PopSurf.VisibleHwnd != IntPtr.Zero) NativeApi.Forward(PopSurf.VisibleHwnd);
        }

        private void OnReloadClick(object sender, RoutedEventArgs e)
        {
            if (PopSurf.VisibleHwnd != IntPtr.Zero) NativeApi.Reload(PopSurf.VisibleHwnd);
        }

        private void OnOpenTabClick(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrWhiteSpace(popUrl))
                onTab?.Invoke(popUrl);
            Close();
        }

        private void OnIdmClick(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrWhiteSpace(popUrl))
                onIdm?.Invoke(popUrl);
        }

        private void OnMinClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

        private void OnMaxClick(object sender, RoutedEventArgs e) =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

        private void OnCloseWinClick(object sender, RoutedEventArgs e) => Close();

        private void OnPopClosed(object? sender, EventArgs e)
        {
            if (host != null)
            {
                PopSurf.Detach(host.Hwnd);
                host.Dispose();
                host = null;
            }
        }
    }
}

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using OrionCE.Bridge;
using OrionCE.Controls;
using OrionCE.Core;

namespace OrionCE.Views
{
    internal sealed class ExtensionFlyout : Window
    {
        private readonly WebSurface surface = new();
        private readonly string url;
        private readonly long profile;
        private readonly EventBus events;
        private WebViewHost? host;
        private static readonly NativeApi.PageReplyCb reply = OnMeasure;
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<nuint, ExtensionFlyout> pending = new();
        private static long sequence;
        private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
        private nuint token;
        private double right, minLeft, availableHeight, footerHeight;
#if MEDIA_QA
        private int lastCount = -2;
#endif

        private static void OnMeasure(nuint id, string value)
        {
            if (!pending.TryRemove(id, out var window)) return;
            window.Dispatcher.InvokeAsync(() =>
            {
                if (window.token != id || window.host == null) return;
                window.token = 0;
                var pair = value.Split(',');
                if (pair.Length != 2 || !int.TryParse(pair[0], out int w) || !int.TryParse(pair[1], out int h)
                    || w < 32 || h < 32) return;
                double width = Math.Min(Math.Clamp(w, 120, 800), window.Owner.ActualWidth);
                double height = Math.Min(h + window.footerHeight, window.availableHeight);
                window.Left = Math.Max(window.minLeft, window.right - width);
                window.Width = width;
                window.Height = height;
                window.timer.Interval = TimeSpan.FromMilliseconds(350);
            });
        }

        internal ExtensionFlyout(Window owner, string title, string url, long profile, EventBus events, IntPtr target, string extensionId)
        {
            Owner = owner;
            Title = title;
            this.url = url;
            this.profile = profile;
            this.events = events;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            var layout = new DockPanel();
            var info = new TextBlock { Height = 32, Padding = new Thickness(10, 7, 8, 0), FontSize = 12,
                ToolTip = "Bloqueos de esta extensión aplicados por Nebula-WebKit en la página actual" };
            info.SetResourceReference(TextBlock.BackgroundProperty, "SurfaceContainerHigh");
            info.SetResourceReference(TextBlock.ForegroundProperty, "OnSurface");
            DockPanel.SetDock(info, Dock.Bottom);
            layout.Children.Add(info);
            layout.Children.Add(surface);
            Content = layout;
            void RefreshCount()
            {
                if (target == IntPtr.Zero)
                {
                    footerHeight = 32;
                    info.Text = "Abre un sitio web para filtrar contenido";
                    info.ToolTip = null;
                    return;
                }
                int count = NativeApi.BlockedCount(target, extensionId);
                info.Visibility = count < 0 ? Visibility.Collapsed : Visibility.Visible;
                footerHeight = count < 0 ? 0 : 32;
                info.Text = count == 1 ? "Nebula-WebKit  ·  1 bloqueo" : $"Nebula-WebKit  ·  {count} bloqueos";
#if MEDIA_QA
                if (lastCount != count) Program.Log($"Filter count={count}");
                lastCount = count;
#endif
            }
            RefreshCount();
            timer.Tick += (_, _) =>
            {
                if (host == null || token != 0) return;
                RefreshCount();
                token = (nuint)System.Threading.Interlocked.Increment(ref sequence);
                pending[token] = this;
                if (!NativeApi.ReadPage(host.Hwnd, token, 2, reply))
                {
                    pending.TryRemove(token, out var ignored);
                    token = 0;
                    timer.Stop();
                }
            };
            Loaded += OnLoaded;
            Deactivated += (_, _) => { if (IsVisible) Close(); };
            Closed += (_, _) =>
            {
                timer.Stop();
                pending.TryRemove(token, out var ignored);
                ComponentDispatcher.ThreadFilterMessage -= OnKey;
                if (host != null)
                {
                    surface.Detach(host.Hwnd);
                    host.Dispose();
                    host = null;
                }
            };
        }

        internal void OpenAt(FrameworkElement anchor)
        {
            var origin = anchor.TranslatePoint(new Point(anchor.ActualWidth, anchor.ActualHeight), Owner);
            var transform = PresentationSource.FromVisual(Owner)!.CompositionTarget.TransformFromDevice;
            var corner = transform.Transform(Owner.PointToScreen(origin));
            var topLeft = transform.Transform(Owner.PointToScreen(new Point()));
            Width = Math.Min(380, Owner.ActualWidth);
            Height = Math.Min(600, Math.Max(160, Owner.ActualHeight - origin.Y - 12));
            availableHeight = Height;
            minLeft = topLeft.X;
            right = corner.X;
            Left = Math.Max(minLeft, right - Width);
            Top = corner.Y + 5;
            Show();
        }

        private void OnLoaded(object sender, RoutedEventArgs args)
        {
            if (host != null || !IsVisible) return;
            ComponentDispatcher.ThreadFilterMessage += OnKey;
            host = new WebViewHost(-1, surface.HostHwnd, profile, events, url);
            surface.Show(host.Hwnd);
            host.LoadUrl(url);
            timer.Start();
        }

        private void OnKey(ref MSG message, ref bool handled)
        {
            if (!handled && IsActive && message.message == 0x100 && message.wParam == (IntPtr)0x1B)
            {
                handled = true;
                Close();
            }
        }
    }
}

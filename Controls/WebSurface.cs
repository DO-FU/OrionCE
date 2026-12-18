using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using OrionCE.Bridge;

namespace OrionCE.Controls
{
    public sealed class WebSurface : HwndHost
    {
        private readonly HashSet<IntPtr> hwndSet = new();
        private IntPtr hostHwnd;
        private IntPtr visHwnd;
        private IntPtr pendHwnd;
        private bool pendRepaint;
        private int lastW;
        private int lastH;

        public IntPtr HostHwnd => hostHwnd;
        public IntPtr VisibleHwnd => visHwnd;
        public bool KeepBgAlive { get; set; } = true;

        public WebSurface()
        {
            IsVisibleChanged += OnVisChanged;
        }

        private void OnVisChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (IsVisible && visHwnd != IntPtr.Zero)
            {
                _ = Dispatcher.InvokeAsync(() =>
                {
                    if (IsVisible && visHwnd != IntPtr.Zero)
                    {
                        SyncBounds(true);
                        _ = Win32Api.SetWindowPos(visHwnd, Win32Api.HWND_TOP, 0, 0, lastW, lastH, Win32Api.SWP_NOACTIVATE);
                        _ = Win32Api.ShowWindow(visHwnd, Win32Api.SW_SHOW);
                        ScheduleRepaint(visHwnd);
                    }
                }, DispatcherPriority.Render);
            }
        }

        protected override HandleRef BuildWindowCore(HandleRef hwndParent)
        {
            // CREATE OPAQUE WIN32 CHILD CONTAINER FOR WEBKIT VIEWS
            int w = Math.Max(1, (int)ActualWidth);
            int h = Math.Max(1, (int)ActualHeight);
            uint style = Win32Api.WS_CHILD | Win32Api.WS_VISIBLE | Win32Api.WS_CLIPCHILDREN | Win32Api.WS_CLIPSIBLINGS;
            hostHwnd = Win32Api.CreateWindowEx(0, "static", string.Empty, style, 0, 0, w, h, hwndParent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);

            foreach (IntPtr child in hwndSet)
            {
                ApplyChildStyle(child);
                _ = Win32Api.SetParent(child, hostHwnd);
                _ = Win32Api.ShowWindow(child, child == visHwnd ? Win32Api.SW_SHOW : Win32Api.SW_HIDE);
            }

            if (visHwnd != IntPtr.Zero)
            {
                IntPtr cur = visHwnd;
                _ = Dispatcher.InvokeAsync(() =>
                {
                    if (visHwnd == cur && IsVisible)
                    {
                        SyncBounds(true);
                        _ = Win32Api.SetWindowPos(cur, Win32Api.HWND_TOP, 0, 0, lastW, lastH, Win32Api.SWP_NOACTIVATE);
                        _ = Win32Api.ShowWindow(cur, Win32Api.SW_SHOW);
                        ScheduleRepaint(cur);
                    }
                }, DispatcherPriority.Render);
            }

            return new HandleRef(this, hostHwnd);
        }

        protected override void DestroyWindowCore(HandleRef hwnd)
        {
            foreach (IntPtr h in hwndSet)
            {
                _ = Win32Api.ShowWindow(h, Win32Api.SW_HIDE);
                _ = Win32Api.SetParent(h, IntPtr.Zero);
            }
            hwndSet.Clear();
            visHwnd = IntPtr.Zero;
            if (hwnd.Handle != IntPtr.Zero)
                _ = Win32Api.DestroyWindow(hwnd.Handle);
            hostHwnd = IntPtr.Zero;
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);
            SyncBounds(false);
        }

        protected override void OnWindowPositionChanged(Rect rcBoundingBox)
        {
            base.OnWindowPositionChanged(rcBoundingBox);
            if (visHwnd == IntPtr.Zero) return;

            int w = Math.Max(1, (int)Math.Round(rcBoundingBox.Width));
            int h = Math.Max(1, (int)Math.Round(rcBoundingBox.Height));
            if (w <= 1 || h <= 1) return;

            if (w != lastW || h != lastH)
            {
                lastW = w;
                lastH = h;
                _ = Win32Api.SetWindowPos(visHwnd, Win32Api.HWND_TOP, 0, 0, w, h, Win32Api.SWP_NOACTIVATE);
                NativeApi.ResizeOrionWindow(visHwnd, w, h);
            }
        }

        public void Attach(IntPtr viewHwnd)
        {
            if (viewHwnd == IntPtr.Zero || !hwndSet.Add(viewHwnd)) return;
            if (hostHwnd != IntPtr.Zero)
            {
                ApplyChildStyle(viewHwnd);
                _ = Win32Api.SetParent(viewHwnd, hostHwnd);
                _ = Win32Api.ShowWindow(viewHwnd, KeepBgAlive ? Win32Api.SW_SHOW : Win32Api.SW_HIDE);
                if (KeepBgAlive)
                    _ = Win32Api.SetWindowPos(viewHwnd, Win32Api.HWND_BOTTOM, -32000, -32000, Math.Max(1, lastW), Math.Max(1, lastH), Win32Api.SWP_NOACTIVATE);
            }
        }

        public void Show(IntPtr viewHwnd)
        {
            if (viewHwnd == IntPtr.Zero) return;
            if (!hwndSet.Contains(viewHwnd))
                Attach(viewHwnd);

            int bw = Math.Max(1, lastW);
            int bh = Math.Max(1, lastH);

            if (visHwnd != IntPtr.Zero && visHwnd != viewHwnd)
            {
                if (KeepBgAlive)
                {
                    // MOVE BACKGROUND TAB OFFSCREEN SO ITS DCOMP SWAPCHAIN NEVER COVERS ACTIVE TAB
                    _ = Win32Api.SetWindowPos(visHwnd, Win32Api.HWND_BOTTOM, -32000, -32000, bw, bh, Win32Api.SWP_NOACTIVATE);
                }
                else
                {
                    _ = Win32Api.ShowWindow(visHwnd, Win32Api.SW_HIDE);
                }
            }

            visHwnd = viewHwnd;
            SyncBounds(true);
            _ = Win32Api.ShowWindow(viewHwnd, Win32Api.SW_SHOW);
            _ = Win32Api.SetWindowPos(viewHwnd, Win32Api.HWND_TOP, 0, 0, Math.Max(1, lastW), Math.Max(1, lastH), Win32Api.SWP_NOACTIVATE | Win32Api.SWP_FRAMECHANGED);
            NativeApi.ResizeOrionWindow(viewHwnd, Math.Max(1, lastW), Math.Max(1, lastH));
            NativeApi.RepaintEngineView(viewHwnd);
            ForceRepaintBurst(viewHwnd);
        }

        public void HideAll()
        {
            if (visHwnd != IntPtr.Zero)
            {
                if (KeepBgAlive)
                    _ = Win32Api.SetWindowPos(visHwnd, Win32Api.HWND_BOTTOM, -32000, -32000, Math.Max(1, lastW), Math.Max(1, lastH), Win32Api.SWP_NOACTIVATE);
                else
                    _ = Win32Api.ShowWindow(visHwnd, Win32Api.SW_HIDE);
                visHwnd = IntPtr.Zero;
            }
        }

        public void Detach(IntPtr viewHwnd)
        {
            if (viewHwnd == IntPtr.Zero || !hwndSet.Remove(viewHwnd)) return;
            if (visHwnd == viewHwnd)
            {
                _ = Win32Api.ShowWindow(visHwnd, Win32Api.SW_HIDE);
                visHwnd = IntPtr.Zero;
            }
            _ = Win32Api.SetParent(viewHwnd, IntPtr.Zero);
        }

        public void SyncBounds(bool force = true)
        {
            if (hostHwnd == IntPtr.Zero || visHwnd == IntPtr.Zero) return;

            DpiScale dpi = VisualTreeHelper.GetDpi(this);
            int w = Math.Max(1, (int)Math.Round(ActualWidth * dpi.DpiScaleX));
            int h = Math.Max(1, (int)Math.Round(ActualHeight * dpi.DpiScaleY));
            if (w <= 1 || h <= 1) return;

            if (!force && w == lastW && h == lastH) return;
            lastW = w;
            lastH = h;

            _ = Win32Api.SetWindowPos(visHwnd, Win32Api.HWND_TOP, 0, 0, w, h, Win32Api.SWP_NOACTIVATE);
            NativeApi.ResizeOrionWindow(visHwnd, w, h);
        }

        public async void ForceRepaintBurst(IntPtr viewHwnd)
        {
            // RECOVER SWAPCHAIN AFTER FULLSCREEN OR MONITOR SIZE TRANSITION
            if (viewHwnd == IntPtr.Zero) return;
            await Task.Delay(80);
            if (viewHwnd == visHwnd)
            {
                SyncBounds(true);
                NativeApi.RepaintEngineView(viewHwnd);
            }
            await Task.Delay(180);
            if (viewHwnd == visHwnd)
            {
                SyncBounds(true);
                NativeApi.RepaintEngineView(viewHwnd);
            }
        }

        private async void ScheduleRepaint(IntPtr viewHwnd)
        {
            // COALESCE REPAINTS DURING RAPID RESIZE OR DEVTOOLS DOCKING
            pendHwnd = viewHwnd;
            if (pendRepaint) return;
            pendRepaint = true;
            await Task.Delay(32);
            pendRepaint = false;
            if (IsVisible && pendHwnd != IntPtr.Zero && pendHwnd == visHwnd)
                NativeApi.RepaintEngineView(pendHwnd);
        }

        private static void ApplyChildStyle(IntPtr viewHwnd)
        {
            long style = (long)Win32Api.GetWindowLong(viewHwnd, Win32Api.GWL_STYLE);
            long next = style | Win32Api.WS_CHILD | Win32Api.WS_CLIPCHILDREN | Win32Api.WS_CLIPSIBLINGS;
            _ = Win32Api.SetWindowLong(viewHwnd, Win32Api.GWL_STYLE, (IntPtr)next);
        }
    }
}

using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OrionCE.Bridge
{
    internal static class PreviewCapture
    {
        [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hwnd, out RectI rect);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr item);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr item);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [StructLayout(LayoutKind.Sequential)] private struct RectI { public int Left, Top, Width, Height; }

        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint type);
        [DllImport("user32.dll")] private static extern int MapWindowPoints(IntPtr source, IntPtr target, ref RectI rect, int count);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);

        internal static BitmapSource? Read(IntPtr view)
        {
            if (view == IntPtr.Zero || !GetClientRect(view, out var r) || r.Width < 10 || r.Height < 10 ||
                (long)r.Width * r.Height > 20000000) return null;
            var root = GetAncestor(view, 2);
            if (root == IntPtr.Zero || IsIconic(root) || !GetClientRect(root, out var bounds)
                || (long)bounds.Width * bounds.Height > 20000000) return null;
            MapWindowPoints(view, root, ref r, 2);
            if (r.Left < 0 || r.Top < 0 || r.Width > bounds.Width || r.Height > bounds.Height) return null;
            var crop = new Int32Rect(r.Left, r.Top, r.Width - r.Left, r.Height - r.Top);
            var source = GetDC(root);
            if (source == IntPtr.Zero) return null;
            var dc = CreateCompatibleDC(source);
            var bitmap = CreateCompatibleBitmap(source, bounds.Width, bounds.Height);
            var old = SelectObject(dc, bitmap);
            try
            {
                if (old == IntPtr.Zero || !PrintWindow(root, dc, 3)) return null;
                var full = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                var scale = 260.0 / crop.Width;
                var image = new TransformedBitmap(new CroppedBitmap(full, crop), new ScaleTransform(scale, scale));
                var pixels = new FormatConvertedBitmap(image, PixelFormats.Bgr32, null, 0);
                var data = new byte[pixels.PixelWidth * pixels.PixelHeight * 4];
                pixels.CopyPixels(data, pixels.PixelWidth * 4, 0);
                var preview = BitmapSource.Create(pixels.PixelWidth, pixels.PixelHeight, 96, 96,
                    PixelFormats.Bgr32, null, data, pixels.PixelWidth * 4);
                preview.Freeze();
                return preview;
            }
            finally
            {
                SelectObject(dc, old);
                DeleteObject(bitmap);
                DeleteDC(dc);
                ReleaseDC(root, source);
            }
        }
    }
}

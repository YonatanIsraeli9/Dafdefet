using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace Dafdefet
{
    static class WindowPlacement
    {
        private const uint NoZOrderOrActivation = 0x0014;

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left, Top, Right, Bottom;
        }

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter,
            int x, int y, int width, int height, uint flags);

        public static void CenterInWorkArea(Window window)
        {
            var handle = new WindowInteropHelper(window).Handle;
            var source = HwndSource.FromHwnd(handle);
            NativeRect current;
            if (source == null || !GetWindowRect(handle, out current)) return;

            var screen = Forms.Screen.FromHandle(handle);
            var area = SafeArea(screen.WorkingArea);
            var placement = Center(area, current.Right - current.Left, current.Bottom - current.Top);
            var scale = source.CompositionTarget.TransformFromDevice;
            window.MinWidth = Math.Min(window.MinWidth, area.Width * scale.M11);
            window.MinHeight = Math.Min(window.MinHeight, area.Height * scale.M22);
            SetWindowPos(handle, IntPtr.Zero, placement.X, placement.Y,
                placement.Width, placement.Height, NoZOrderOrActivation);
        }

        internal static Drawing.Rectangle Center(Drawing.Rectangle area, int width, int height)
        {
            width = Math.Max(1, Math.Min(width, area.Width));
            height = Math.Max(1, Math.Min(height, area.Height));
            return new Drawing.Rectangle(area.Left + (area.Width - width) / 2,
                area.Top + (area.Height - height) / 2, width, height);
        }

        private static Drawing.Rectangle SafeArea(Drawing.Rectangle area)
        {
            var inset = Math.Min(10, Math.Max(0, Math.Min(area.Width, area.Height) / 12));
            area.Inflate(-inset, -inset);
            return area;
        }

        internal static Drawing.Rectangle Bounds(Window window)
        {
            NativeRect rect;
            if (!GetWindowRect(new WindowInteropHelper(window).Handle, out rect)) return Drawing.Rectangle.Empty;
            return Drawing.Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
        }
    }
}

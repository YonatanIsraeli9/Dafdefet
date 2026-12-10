using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Dafdefet
{
    static class BlueLightFilter
    {
        // White is where the old amber overlay removed the largest fraction of linear blue.
        // One code value of margin covers rounding in the previous alpha blend.
        private static readonly byte[] WhiteBlue = { 255, 235, 215, 196 };
        private static readonly byte[][] curves = WhiteBlue.Select(GetCurve).ToArray();

        private static byte[] GetCurve(byte white)
        {
            var transmission = Color.FromRgb(0, 0, white).ScB;
            var curve = new byte[256];
            for (var i = 0; i < curve.Length; i++)
                curve[i] = Color.FromScRgb(1, 0, 0, Color.FromRgb(0, 0, (byte)i).ScB * transmission).B;
            return curve;
        }

        internal static byte FilterBlue(byte blue, int level) { return curves[level][blue]; }

        internal static Color Apply(Color color, int level)
        {
            if (level != 0) color.B = FilterBlue(color.B, level);
            return color;
        }

        internal static unsafe BitmapSource Apply(BitmapSource original, int level)
        {
            if (level == 0 || original == null) return original;
            var source = original;
            if (source.Format != PixelFormats.Bgr24 && source.Format != PixelFormats.Bgr32 && source.Format != PixelFormats.Bgra32)
                source = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            var width = source.PixelWidth;
            var height = source.PixelHeight;
            var bytesPerPixel = source.Format.BitsPerPixel / 8;
            var curve = curves[level];
            var rect = new Int32Rect(0, 0, width, height);
            var rowBytes = checked(width * bytesPerPixel);
            var stride = checked(rowBytes + 3) & ~3;
            var size = checked(stride * height);
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                source.CopyPixels(rect, buffer, size, stride);
                var first = (byte*)buffer;
                for (var y = 0; y < height; y++)
                {
                    var row = first + y * stride;
                    for (var i = 0; i < rowBytes; i += bytesPerPixel) row[i] = curve[row[i]];
                }
                // BitmapSource.Create copies the pixels into an immutable WIC bitmap.
                var result = BitmapSource.Create(width, height, original.DpiX, original.DpiY, source.Format, null, buffer, size, stride);
                result.Freeze();
                return result;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
    }

    sealed partial class MainWindow
    {
        private sealed class RasterSlot
        {
            public BitmapSource Original;
            public Action<BitmapSource> Show;
            private int appliedLevel = -1;

            public void SetSource(BitmapSource source, int level)
            {
                if (!ReferenceEquals(Original, source))
                {
                    Original = source;
                    appliedLevel = -1;
                }
                Apply(level);
            }

            public void Apply(int level)
            {
                if (appliedLevel == level) return;
                Show(BlueLightFilter.Apply(Original, level));
                appliedLevel = level;
            }
        }

        private readonly ConditionalWeakTable<FrameworkElement, RasterSlot> rasterSlots =
            new ConditionalWeakTable<FrameworkElement, RasterSlot>();
        private readonly HashSet<RasterSlot> loadedRasters = new HashSet<RasterSlot>();

        private Color FilterColor(Color color) { return BlueLightFilter.Apply(color, Prefs.FilterLevel); }

        private void ShowRaster(Image image, BitmapSource source)
        {
            RasterSlot slot;
            if (!rasterSlots.TryGetValue(image, out slot)) slot = AttachRaster(image, bitmap => image.Source = bitmap);
            slot.SetSource(source, Prefs.FilterLevel);
        }

        private BitmapSource OriginalRaster(Image image)
        {
            RasterSlot slot;
            return rasterSlots.TryGetValue(image, out slot) ? slot.Original : (BitmapSource)image.Source;
        }

        private RasterSlot AttachRaster(FrameworkElement element, Action<BitmapSource> show)
        {
            var slot = new RasterSlot { Show = show };
            rasterSlots.Add(element, slot);
            if (element.IsLoaded) loadedRasters.Add(slot);
            element.Loaded += delegate
            {
                loadedRasters.Add(slot);
                slot.Apply(Prefs.FilterLevel);
            };
            element.Unloaded += delegate
            {
                loadedRasters.Remove(slot);
                if (Prefs.FilterLevel == 0) return;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!element.IsLoaded) slot.Apply(0);
                }), DispatcherPriority.Background);
            };
            return slot;
        }

        private void ApplyBlueLightFilter()
        {
            var level = Prefs.FilterLevel;
            foreach (var raster in loadedRasters) raster.Apply(level);
        }
    }
}

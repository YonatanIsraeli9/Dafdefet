using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Foundation;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Dafdefet
{
    sealed class PdfBook
    {
        private readonly PdfDocument document;
        private Task<double[]> pageRatios;
        private static volatile bool usedWindowsPdf;
        public static bool UsedWindowsPdf { get { return usedWindowsPdf; } }

        private PdfBook(PdfDocument document) { this.document = document; }

        public int Count { get { return checked((int)document.PageCount); } }

        public static async Task<PdfBook> OpenAsync(string path, string password)
        {
            usedWindowsPdf = true;
            var file = await Result(StorageFile.GetFileFromPathAsync(path));
            var document = await Result(password == null
                ? PdfDocument.LoadFromFileAsync(file)
                : PdfDocument.LoadFromFileAsync(file, password));
            if (document.PageCount == 0) throw new InvalidDataException("קובץ ה־PDF אינו מכיל עמודים.");
            return new PdfBook(document);
        }

        public async Task<BitmapImage> RenderAsync(int index, int width)
        {
            using (var page = document.GetPage((uint)index))
            using (var output = new InMemoryRandomAccessStream())
            {
                var options = new PdfPageRenderOptions();
                var ratio = page.Size.Height / Math.Max(1, page.Size.Width);
                options.DestinationWidth = (uint)Math.Max(1, Math.Min(width, 4600 / Math.Max(1, ratio)));
                var render = page.RenderToStreamAsync(output, options);
                try
                {
                    while (render.Status == AsyncStatus.Started) await Task.Delay(12);
                    render.GetResults();
                }
                finally { render.Close(); }
                using (var input = output.GetInputStreamAt(0))
                using (var reader = new DataReader(input))
                {
                    var size = await Result(reader.LoadAsync(checked((uint)output.Size)));
                    var bytes = new byte[size];
                    reader.ReadBytes(bytes);
                    using (var pixels = new MemoryStream(bytes))
                    {
                        var image = new BitmapImage();
                        image.BeginInit();
                        image.CacheOption = BitmapCacheOption.OnLoad;
                        image.StreamSource = pixels;
                        image.EndInit();
                        image.Freeze();
                        return image;
                    }
                }
            }
        }

        public Task<double[]> PageRatiosAsync()
        {
            return pageRatios ?? (pageRatios = Task.Run(() =>
            {
                var ratios = new double[Count];
                for (var i = 0; i < ratios.Length; i++)
                    using (var page = document.GetPage((uint)i))
                        ratios[i] = page.Size.Height / (double)Math.Max(1, page.Size.Width);
                return ratios;
            }));
        }

        private static async Task<T> Result<T>(IAsyncOperation<T> operation)
        {
            try
            {
                while (operation.Status == AsyncStatus.Started) await Task.Delay(12);
                return operation.GetResults();
            }
            finally { operation.Close(); }
        }
    }
}

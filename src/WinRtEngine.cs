using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using Windows.Data.Pdf;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace PdfPower
{
    /// <summary>
    /// Fallback engine: the PDF renderer built into Windows (Windows.Data.Pdf), used when pdfium.dll
    /// is missing or can't open a file. It mis-decodes some JPEG 2000 / JBIG2 scans, hence PDFium first.
    /// </summary>
    sealed class WinRtEngine : IPdfEngine
    {
        const long InMemoryLimit = 256L * 1024 * 1024;

        readonly object gate = new object();
        PdfDocument doc;
        double unitFactor = 1.0; // output pixels per requested "destination" unit

        public string Name { get { return "Windows"; } }
        public int PageCount { get; private set; }
        public SizeF[] PageSizes { get; private set; }

        WinRtEngine() { }

        public static WinRtEngine Open(string path, string password)
        {
            PdfDocument d;
            long length = new FileInfo(path).Length;
            if (length <= InMemoryLimit)
            {
                // Read the whole file into memory so it isn't kept locked while it's open
                // (you can still overwrite or delete it) and pages render without touching the disk.
                byte[] bytes = File.ReadAllBytes(path);
                var mem = new InMemoryRandomAccessStream();
                using (var writer = new DataWriter(mem.GetOutputStreamAt(0)))
                {
                    writer.WriteBytes(bytes);
                    WinRT.Wait(writer.StoreAsync());
                    WinRT.Wait(writer.FlushAsync());
                    writer.DetachStream();
                }
                d = string.IsNullOrEmpty(password)
                    ? WinRT.Wait(PdfDocument.LoadFromStreamAsync(mem))
                    : WinRT.Wait(PdfDocument.LoadFromStreamAsync(mem, password));
            }
            else
            {
                StorageFile file = WinRT.Wait(StorageFile.GetFileFromPathAsync(path));
                d = string.IsNullOrEmpty(password)
                    ? WinRT.Wait(PdfDocument.LoadFromFileAsync(file))
                    : WinRT.Wait(PdfDocument.LoadFromFileAsync(file, password));
            }

            var r = new WinRtEngine();
            r.doc = d;
            r.PageCount = (int)d.PageCount;
            r.PageSizes = new SizeF[r.PageCount];
            for (int i = 0; i < r.PageCount; i++)
            {
                using (PdfPage p = d.GetPage((uint)i))
                {
                    Windows.Foundation.Size s = p.Size;
                    r.PageSizes[i] = new SizeF((float)Math.Max(1, s.Width), (float)Math.Max(1, s.Height));
                }
            }
            if (r.PageCount > 0) r.ProbeUnitFactor();
            return r;
        }

        /// <summary>
        /// Windows.Data.Pdf multiplies the requested destination size by a DPI factor of its own
        /// choosing. Measure it once so we can ask for exact pixel sizes.
        /// </summary>
        void ProbeUnitFactor()
        {
            const int probe = 200;
            using (Bitmap b = RenderRaw(0, probe, probe, RectangleF.Empty))
            {
                if (b != null && b.Width > 0) unitFactor = b.Width / (double)probe;
            }
        }

        /// <summary>Renders the page area src (DIPs; empty = whole page) into a bitmap of about pxW x pxH pixels.</summary>
        public Bitmap RenderRegion(int index, RectangleF src, int pxW, int pxH, bool forPrint)
        {
            uint dw = (uint)Math.Max(1, Math.Round(pxW / unitFactor));
            uint dh = (uint)Math.Max(1, Math.Round(pxH / unitFactor));
            return RenderRaw(index, dw, dh, src);
        }

        Bitmap RenderRaw(int index, uint destW, uint destH, RectangleF src)
        {
            lock (gate)
            {
                if (doc == null) return null;
                using (PdfPage page = doc.GetPage((uint)index))
                using (var ms = new InMemoryRandomAccessStream())
                {
                    var o = new PdfPageRenderOptions();
                    o.DestinationWidth = destW;
                    o.DestinationHeight = destH;
                    o.BitmapEncoderId = BitmapEncoder.BmpEncoderId; // far faster than the default PNG
                    if (!src.IsEmpty) o.SourceRect = new Rect(src.X, src.Y, src.Width, src.Height);
                    WinRT.Wait(page.RenderToStreamAsync(ms, o));

                    using (var reader = new DataReader(ms.GetInputStreamAt(0)))
                    {
                        WinRT.Wait(reader.LoadAsync((uint)ms.Size));
                        return ReadBmp(reader, (int)ms.Size);
                    }
                }
            }
        }

        /// <summary>
        /// Copies a 32-bit BMP row by row straight into a premultiplied bitmap (the fastest format for
        /// GDI+ to draw), without a page-sized temporary array.
        /// </summary>
        static Bitmap ReadBmp(DataReader reader, int total)
        {
            var head = new byte[54];
            reader.ReadBytes(head);
            int offset = BitConverter.ToInt32(head, 10);
            int w = BitConverter.ToInt32(head, 18);
            int h = BitConverter.ToInt32(head, 22);
            int bpp = BitConverter.ToInt16(head, 28);
            int compression = BitConverter.ToInt32(head, 30);

            if (bpp != 32 || (compression != 0 && compression != 3) || w <= 0 || h == 0 || offset < 54)
            {
                // Unexpected layout: let GDI+ decode the whole file.
                var all = new byte[total];
                System.Buffer.BlockCopy(head, 0, all, 0, head.Length);
                var rest = new byte[total - head.Length];
                reader.ReadBytes(rest);
                System.Buffer.BlockCopy(rest, 0, all, head.Length, rest.Length);
                using (var ms = new MemoryStream(all))
                using (var tmp = new Bitmap(ms))
                {
                    var copy = new Bitmap(tmp.Width, tmp.Height, PixelFormat.Format32bppPArgb);
                    using (Graphics g = Graphics.FromImage(copy)) g.DrawImage(tmp, 0, 0, tmp.Width, tmp.Height);
                    return copy;
                }
            }
            if (offset > 54) reader.ReadBytes(new byte[offset - 54]);

            bool bottomUp = h > 0;
            h = Math.Abs(h);
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try
            {
                var row = new byte[w * 4];
                for (int i = 0; i < h; i++)
                {
                    reader.ReadBytes(row);
                    int y = bottomUp ? h - 1 - i : i;
                    Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, row.Length);
                }
            }
            finally
            {
                bmp.UnlockBits(data);
            }
            return bmp;
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (doc != null)
                {
                    try { Marshal.ReleaseComObject(doc); } catch { }
                    doc = null; // releases the file
                }
            }
        }
    }
}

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
    /// A loaded PDF, rendered with the PDF engine built into Windows (Windows.Data.Pdf).
    /// Page sizes are in DIPs (1/96 inch). All methods block, so call them off the UI thread.
    /// </summary>
    sealed class PdfDoc : IDisposable
    {
        public const int WrongPasswordHResult = unchecked((int)0x8007052B);
        const long InMemoryLimit = 256L * 1024 * 1024;

        readonly object gate = new object();
        PdfDocument doc;
        double unitFactor = 1.0; // output pixels per requested "destination" unit

        public string FilePath { get; private set; }
        public string FileName { get { return Path.GetFileName(FilePath); } }
        public int PageCount { get; private set; }
        public SizeF[] PageSizes { get; private set; }

        PdfDoc() { }

        public static PdfDoc Open(string path, string password)
        {
            path = Path.GetFullPath(path);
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

            var r = new PdfDoc();
            r.doc = d;
            r.FilePath = path;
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

        /// <summary>
        /// Renders a page (or the part of it given by src, in DIPs) at scale pixels per DIP.
        /// Returns null if the document was closed.
        /// </summary>
        public Bitmap Render(int index, double scale, RectangleF src)
        {
            SizeF ps = PageSizes[index];
            double w = (src.IsEmpty ? ps.Width : src.Width) * scale;
            double h = (src.IsEmpty ? ps.Height : src.Height) * scale;
            uint dw = (uint)Math.Max(1, Math.Round(w / unitFactor));
            uint dh = (uint)Math.Max(1, Math.Round(h / unitFactor));
            return RenderRaw(index, dw, dh, src);
        }

        /// <summary>Renders the page area src (DIPs) into a bitmap of about pxW x pxH pixels.</summary>
        public Bitmap RenderRegion(int index, RectangleF src, int pxW, int pxH)
        {
            uint dw = (uint)Math.Max(1, Math.Round(pxW / unitFactor));
            uint dh = (uint)Math.Max(1, Math.Round(pxH / unitFactor));
            return RenderRaw(index, dw, dh, src);
        }

        /// <summary>
        /// Renders a whole page at scale pixels per DIP by stitching 1024px tiles. Big single renders make the
        /// Windows PDF engine hold on to large buffers; same-size tiles keep its memory flat. Used for printing.
        /// </summary>
        public Bitmap RenderTiled(int index, double scale, PixelFormat format)
        {
            const int T = 1024;
            SizeF ps = PageSizes[index];
            int w = Math.Max(1, (int)Math.Ceiling(ps.Width * scale - 0.01));
            int h = Math.Max(1, (int)Math.Ceiling(ps.Height * scale - 0.01));
            var result = new Bitmap(w, h, format);
            using (Graphics g = Graphics.FromImage(result))
            {
                g.Clear(Color.White);
                g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                for (int y = 0; y < h; y += T)
                    for (int x = 0; x < w; x += T)
                    {
                        int tw = Math.Min(T, w - x), th = Math.Min(T, h - y);
                        var src = new RectangleF((float)(x / scale), (float)(y / scale), (float)(tw / scale), (float)(th / scale));
                        using (Bitmap tile = RenderRegion(index, src, tw, th))
                        {
                            if (tile == null) { result.Dispose(); return null; }
                            g.DrawImage(tile, new Rectangle(x, y, tw, th), 0, 0, Math.Min(tw, tile.Width), Math.Min(th, tile.Height), GraphicsUnit.Pixel);
                        }
                    }
            }
            return result;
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

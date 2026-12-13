using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace PdfPower
{
    /// <summary>A PDF rendering engine. Page sizes are in DIPs (1/96 inch). Calls block; use them off the UI thread.</summary>
    interface IPdfEngine : IDisposable
    {
        string Name { get; }
        int PageCount { get; }
        SizeF[] PageSizes { get; }

        /// <summary>Renders the page area src (DIPs; empty = whole page) into a pxW x pxH bitmap, or null if closed.</summary>
        Bitmap RenderRegion(int index, RectangleF src, int pxW, int pxH, bool forPrint);
    }

    /// <summary>Thrown when a PDF can't be opened. HResult carries PdfDoc.WrongPasswordHResult for password errors.</summary>
    sealed class PdfOpenException : Exception
    {
        public PdfOpenException(string message, int hresult) : base(message)
        {
            HResult = hresult;
        }
    }

    /// <summary>
    /// A loaded PDF. Renders with PDFium (Chrome's PDF engine, pdfium.dll next to the exe) and falls back to
    /// the engine built into Windows if pdfium.dll is missing or can't open the file.
    /// </summary>
    sealed class PdfDoc : IDisposable
    {
        public const int WrongPasswordHResult = unchecked((int)0x8007052B);

        readonly IPdfEngine engine;

        public string FilePath { get; private set; }
        public string FileName { get { return Path.GetFileName(FilePath); } }
        public string EngineName { get { return engine.Name; } }
        public int PageCount { get { return engine.PageCount; } }
        public SizeF[] PageSizes { get { return engine.PageSizes; } }

        PdfDoc(string path, IPdfEngine e)
        {
            FilePath = path;
            engine = e;
        }

        public static PdfDoc Open(string path, string password)
        {
            path = Path.GetFullPath(path);
            Exception pdfiumError = null;
            if (PdfiumEngine.IsAvailable)
            {
                try
                {
                    return new PdfDoc(path, PdfiumEngine.Open(path, password));
                }
                catch (Exception ex)
                {
                    if (ex.HResult == WrongPasswordHResult) throw;
                    pdfiumError = ex;
                }
            }
            try
            {
                return new PdfDoc(path, WinRtEngine.Open(path, password));
            }
            catch (Exception)
            {
                if (pdfiumError != null) throw pdfiumError; // PDFium's message is usually the clearer one
                throw;
            }
        }

        /// <summary>Renders a page (or the part given by src, in DIPs) at scale pixels per DIP.</summary>
        public Bitmap Render(int index, double scale, RectangleF src)
        {
            SizeF ps = PageSizes[index];
            int w = Math.Max(1, (int)Math.Ceiling((src.IsEmpty ? ps.Width : src.Width) * scale - 0.01));
            int h = Math.Max(1, (int)Math.Ceiling((src.IsEmpty ? ps.Height : src.Height) * scale - 0.01));
            return engine.RenderRegion(index, src, w, h, false);
        }

        /// <summary>Renders the page area src (DIPs) into a pxW x pxH bitmap.</summary>
        public Bitmap RenderRegion(int index, RectangleF src, int pxW, int pxH)
        {
            return engine.RenderRegion(index, src, pxW, pxH, false);
        }

        /// <summary>
        /// Renders a whole page for printing at scale pixels per DIP, stitched from 1024px tiles so neither
        /// engine needs one huge buffer.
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
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                for (int y = 0; y < h; y += T)
                    for (int x = 0; x < w; x += T)
                    {
                        int tw = Math.Min(T, w - x), th = Math.Min(T, h - y);
                        var src = new RectangleF((float)(x / scale), (float)(y / scale), (float)(tw / scale), (float)(th / scale));
                        using (Bitmap tile = engine.RenderRegion(index, src, tw, th, true))
                        {
                            if (tile == null) { result.Dispose(); return null; }
                            g.DrawImage(tile, new Rectangle(x, y, tw, th), 0, 0, Math.Min(tw, tile.Width), Math.Min(th, tile.Height), GraphicsUnit.Pixel);
                        }
                    }
            }
            return result;
        }

        public void Dispose()
        {
            engine.Dispose();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.Threading.Tasks;

namespace PdfPower
{
    /// <summary>Prints PDF pages: each page is rendered at up to 300 dpi and fitted to the printable area.</summary>
    static class PdfPrinter
    {
        public static List<int> PagesFor(PrinterSettings ps, int pageCount, int currentPage)
        {
            var pages = new List<int>();
            if (ps.PrintRange == PrintRange.SomePages)
                for (int i = Math.Max(1, ps.FromPage); i <= Math.Min(pageCount, ps.ToPage); i++) pages.Add(i - 1);
            else if (ps.PrintRange == PrintRange.CurrentPage)
                pages.Add(currentPage);
            else
                for (int i = 0; i < pageCount; i++) pages.Add(i);
            return pages;
        }

        public static void Attach(PrintDocument pd, PdfDoc d, List<int> pages)
        {
            int next = 0;
            pd.BeginPrint += (s, e) => { next = 0; };
            pd.QueryPageSettings += (s, e) =>
            {
                // Portrait or landscape per page, to match the PDF.
                SizeF sz = d.PageSizes[pages[next]];
                e.PageSettings.Landscape = sz.Width > sz.Height;
            };
            pd.PrintPage += (s, e) =>
            {
                int p = pages[next];
                SizeF sz = d.PageSizes[p];
                // Printable area in 1/100 inch. The graphics origin sits at its top-left corner;
                // PrintableArea is reported for portrait, so swap it for landscape pages.
                RectangleF pa = e.PageSettings.PrintableArea;
                bool land = e.PageSettings.Landscape;
                RectangleF area = pa.Width > 0 && pa.Height > 0
                    ? new RectangleF(0, 0, land ? pa.Height : pa.Width, land ? pa.Width : pa.Height)
                    : new RectangleF(0, 0, e.PageBounds.Width, e.PageBounds.Height);
                float pageW = sz.Width / 96f * 100f, pageH = sz.Height / 96f * 100f;
                float k = Math.Min(area.Width / pageW, area.Height / pageH);
                var dest = new RectangleF(area.X + (area.Width - pageW * k) / 2, area.Y + (area.Height - pageH * k) / 2,
                                          pageW * k, pageH * k);

                double dpi = Math.Min(300, Math.Max(150, e.Graphics.DpiX));
                double pxPerDip = (dest.Width / 100.0 * dpi) / sz.Width;
                // Rendered off the UI thread; opaque 24-bit so printer drivers take the fast path.
                using (Bitmap bmp = Task.Run(() => d.RenderTiled(p, pxPerDip, PixelFormat.Format24bppRgb)).Result)
                {
                    if (bmp != null)
                    {
                        e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        e.Graphics.DrawImage(bmp, dest);
                    }
                }
                next++;
                e.HasMorePages = next < pages.Count;
            };
        }
    }
}

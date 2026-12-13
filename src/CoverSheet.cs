using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PdfPower
{
    /// <summary>
    /// A cover sheet: one image with the cover (page 1) of every PDF in a folder, three per row,
    /// in the same natural order File Explorer uses (Issue 2 before Issue 10).
    /// </summary>
    static class CoverSheet
    {
        public const int Columns = 3;
        const int MaxCellWidth = 600;   // cover width in pixels
        const int MinCellWidth = 200;
        const int MaxHeight = 30000;    // keeps very big folders within what JPEG and memory allow

        public sealed class Cover : IDisposable
        {
            public string Name;
            public Bitmap Image;   // null when there's no cover
            public string Note;    // why there's no cover

            public void Dispose()
            {
                if (Image != null) { Image.Dispose(); Image = null; }
            }
        }

        /// <summary>PDFs directly in the folder, in File Explorer's natural order.</summary>
        public static List<string> PdfsIn(string folder)
        {
            var files = new List<string>(Directory.GetFiles(folder, "*.pdf"));
            files.Sort((a, b) => StrCmpLogicalW(Path.GetFileName(a), Path.GetFileName(b)));
            return files;
        }

        /// <summary>Cover width so that the whole sheet stays under MaxHeight.</summary>
        public static int CellWidthFor(int count)
        {
            int rows = Math.Max(1, (count + Columns - 1) / Columns);
            int w = (int)(MaxHeight / (rows * 1.6));
            return Math.Max(MinCellWidth, Math.Min(MaxCellWidth, w));
        }

        /// <summary>Renders page 1 of a PDF at the given width. askPassword(fileName, retry) returns null to skip.</summary>
        public static Cover Load(string path, int width, Func<string, bool, string> askPassword)
        {
            var c = new Cover { Name = Path.GetFileNameWithoutExtension(path) };
            string password = null;
            bool asked = false, triedSaved = false;
            while (true)
            {
                try
                {
                    using (PdfDoc d = PdfDoc.Open(path, password))
                    {
                        if (d.PageCount == 0) { c.Note = "No pages"; return c; }
                        SizeF ps = d.PageSizes[0];
                        double scale = Math.Min(width / (double)ps.Width, width * 1.5 / ps.Height);
                        c.Image = d.Render(0, scale, RectangleF.Empty);
                        if (c.Image == null) c.Note = "Could not be read";
                    }
                    if (asked && password != null) PasswordStore.SaveForFile(path, password); // typed in, so remember it
                    return c;
                }
                catch (Exception ex)
                {
                    if (ex.HResult == PdfDoc.WrongPasswordHResult && !triedSaved)
                    {
                        triedSaved = true;
                        password = PasswordStore.LookupFile(path);
                        if (password != null) continue;
                    }
                    if (ex.HResult == PdfDoc.WrongPasswordHResult && askPassword != null)
                    {
                        password = askPassword(Path.GetFileName(path), asked);
                        asked = true;
                        if (password != null) continue;
                        c.Note = "Password protected";
                        return c;
                    }
                    c.Note = "Could not be read";
                    return c;
                }
            }
        }

        /// <summary>Lays the covers out three per row under a title and saves the sheet as JPEG or PNG (by extension).</summary>
        public static void Save(IList<Cover> covers, string title, int cellW, string path)
        {
            int gap = Math.Max(16, cellW / 15);
            int margin = gap;
            int rows = (covers.Count + Columns - 1) / Columns;

            using (var titleFont = new Font("Segoe UI Semibold", Math.Max(18, cellW / 11f), GraphicsUnit.Pixel))
            using (var countFont = new Font("Segoe UI", Math.Max(12, cellW / 22f), GraphicsUnit.Pixel))
            using (var captionFont = new Font("Segoe UI", Math.Max(11, cellW / 24f), GraphicsUnit.Pixel))
            {
                int titleH = titleFont.Height + gap;
                int captionH = (int)(captionFont.Height * 1.8);
                int placeholderH = (int)(cellW * 1.3);

                var rowH = new int[rows];
                for (int i = 0; i < covers.Count; i++)
                {
                    int h = covers[i].Image != null ? covers[i].Image.Height : placeholderH;
                    rowH[i / Columns] = Math.Max(rowH[i / Columns], h);
                }

                int width = 2 * margin + Columns * cellW + (Columns - 1) * gap;
                int height = margin + titleH + margin;
                for (int r = 0; r < rows; r++) height += rowH[r] + captionH + (r > 0 ? gap : 0);

                using (var sheet = new Bitmap(width, height, PixelFormat.Format24bppRgb))
                using (Graphics g = Graphics.FromImage(sheet))
                {
                    g.Clear(Theme.Black);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;

                    // Title: folder name in cyan, PDF count beside it.
                    var flags = TextFormatFlags.Left | TextFormatFlags.Bottom | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
                    Size ts = TextRenderer.MeasureText(g, title, titleFont, Size.Empty, flags);
                    TextRenderer.DrawText(g, title, titleFont, new Rectangle(margin, margin, width - 2 * margin, titleFont.Height), Theme.Accent, flags | TextFormatFlags.EndEllipsis);
                    string count = covers.Count == 1 ? "1 PDF" : covers.Count + " PDFs";
                    int cx = margin + Math.Min(ts.Width, width - 2 * margin) + gap / 2;
                    TextRenderer.DrawText(g, count, countFont, new Rectangle(cx, margin, Math.Max(0, width - margin - cx), titleFont.Height - titleFont.Height / 8), Theme.TextDim, flags);

                    int y = margin + titleH;
                    using (var border = new Pen(Theme.Separator))
                    using (var placeholderFill = new SolidBrush(Theme.Surface))
                    {
                        for (int r = 0; r < rows; r++)
                        {
                            for (int col = 0; col < Columns; col++)
                            {
                                int i = r * Columns + col;
                                if (i >= covers.Count) break;
                                Cover c = covers[i];
                                int x = margin + col * (cellW + gap);
                                if (c.Image != null)
                                {
                                    int ix = x + (cellW - c.Image.Width) / 2;
                                    g.DrawImage(c.Image, ix, y, c.Image.Width, c.Image.Height);
                                    g.DrawRectangle(border, ix, y, c.Image.Width - 1, c.Image.Height - 1);
                                }
                                else
                                {
                                    var box = new Rectangle(x, y, cellW, placeholderH);
                                    g.FillRectangle(placeholderFill, box);
                                    g.DrawRectangle(border, box.X, box.Y, box.Width - 1, box.Height - 1);
                                    TextRenderer.DrawText(g, c.Note ?? "No cover", countFont, box, Theme.TextDim,
                                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak);
                                }
                                TextRenderer.DrawText(g, c.Name, captionFont, new Rectangle(x, y + rowH[r], cellW, captionH), Theme.Text,
                                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                            }
                            y += rowH[r] + captionH + gap;
                        }
                    }

                    if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                    {
                        sheet.Save(path, ImageFormat.Png);
                    }
                    else
                    {
                        ImageCodecInfo jpeg = Array.Find(ImageCodecInfo.GetImageEncoders(), e => e.FormatID == ImageFormat.Jpeg.Guid);
                        using (var p = new EncoderParameters(1))
                        {
                            p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 90L);
                            sheet.Save(path, jpeg, p);
                        }
                    }
                }
            }
        }

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        static extern int StrCmpLogicalW(string a, string b);
    }
}

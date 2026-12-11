// Draws the PDF Power icon (black tile, cyan page with a lightning bolt) and writes a multi-size .ico.
// Built and run by build.cmd: MakeIcon.exe <output.ico>
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

static class MakeIcon
{
    static readonly Color Cyan = Color.FromArgb(0, 229, 255);

    static void Main(string[] args)
    {
        string outPath = args.Length > 0 ? args[0] : "app.ico";
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 };
        var images = new List<byte[]>();
        foreach (int s in sizes)
        {
            using (Bitmap b = Draw(s))
            using (var ms = new MemoryStream())
            {
                b.Save(ms, ImageFormat.Png);
                images.Add(ms.ToArray());
            }
        }

        using (var f = new BinaryWriter(File.Create(outPath)))
        {
            f.Write((short)0); f.Write((short)1); f.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                f.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                f.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                f.Write((byte)0); f.Write((byte)0);
                f.Write((short)1); f.Write((short)32);
                f.Write(images[i].Length); f.Write(offset);
                offset += images[i].Length;
            }
            foreach (byte[] img in images) f.Write(img);
        }
        Console.WriteLine("wrote " + Path.GetFullPath(outPath));
    }

    static Bitmap Draw(int s)
    {
        var b = new Bitmap(s, s, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(b))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            float u = s / 32f;

            // black rounded tile
            using (GraphicsPath tile = Rounded(new RectangleF(0.5f * u, 0.5f * u, 31 * u, 31 * u), 6 * u))
            using (var bg = new SolidBrush(Color.FromArgb(255, 5, 5, 5)))
            {
                g.FillPath(bg, tile);
                if (s >= 24)
                    using (var edge = new Pen(Color.FromArgb(120, Cyan), Math.Max(1f, 0.8f * u))) g.DrawPath(edge, tile);
            }

            // page with folded corner
            if (s >= 20)
            {
                var page = new PointF[]
                {
                    new PointF(8 * u, 5 * u), new PointF(19 * u, 5 * u), new PointF(25 * u, 11 * u),
                    new PointF(25 * u, 27 * u), new PointF(8 * u, 27 * u)
                };
                using (var pen = new Pen(Cyan, Math.Max(1f, 1.6f * u)))
                {
                    pen.LineJoin = LineJoin.Round;
                    g.DrawPolygon(pen, page);
                    g.DrawLines(pen, new[] { new PointF(19 * u, 5 * u), new PointF(19 * u, 11 * u), new PointF(25 * u, 11 * u) });
                }
            }

            // lightning bolt
            float bx = s >= 20 ? 0 : -0.5f * u, by = s >= 20 ? 1.5f * u : 0, k = s >= 20 ? 1f : 1.25f;
            Func<float, float, PointF> P = (x, y) => new PointF((16 + (x - 16) * k + bx) * u, (16 + (y - 16) * k + by) * u);
            var bolt = new PointF[]
            {
                P(18.5f, 8.5f), P(11.5f, 17.5f), P(15.5f, 17.5f), P(13.5f, 24.5f), P(21f, 14.5f), P(16.8f, 14.5f)
            };
            using (var br = new SolidBrush(Cyan)) g.FillPolygon(br, bolt);
        }
        return b;
    }

    static GraphicsPath Rounded(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}

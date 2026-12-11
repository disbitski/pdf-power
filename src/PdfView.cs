using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PdfPower
{
    /// <summary>
    /// Continuous vertical page view. Coordinates: the document is laid out in DIPs (page units);
    /// (ox, oy) is the document point at the top-left of the viewport and scale is screen pixels per DIP.
    /// </summary>
    sealed class PdfView : Control
    {
        const float Gap = 10f;                 // DIPs between and around pages
        const double ZoomStep = 1.2;           // Z zooms 20%
        const int TilePx = 1024;               // pages render as fixed-size tiles: keeps memory flat at any zoom
        const double PreviewPixels = 400e3;    // low-res whole-page placeholder shown until tiles arrive
        const long TileBudgetPixels = 20L * 1000 * 1000;

        struct TileKey : IEquatable<TileKey>
        {
            public int Page, X, Y;
            public long Scale;
            public TileKey(int page, int x, int y, double scale)
            {
                Page = page; X = x; Y = y; Scale = BitConverter.DoubleToInt64Bits(scale);
            }
            public bool Equals(TileKey o) { return Page == o.Page && X == o.X && Y == o.Y && Scale == o.Scale; }
            public override bool Equals(object o) { return o is TileKey && Equals((TileKey)o); }
            public override int GetHashCode() { return (Page * 397 ^ X * 7919 ^ Y * 104729) ^ Scale.GetHashCode(); }
        }

        sealed class Tile
        {
            public Bitmap Bmp;          // null = render failed
            public double Scale;
            public int Page;
            public Rectangle Px;        // area in page pixels at Scale
        }

        sealed class Job
        {
            public bool Preview;
            public int Page;
            public double Scale;
            public Rectangle Px;
            public TileKey Key;
        }

        PdfDoc doc;
        float[] tops = new float[0];
        float docW, docH;
        double scale = 1, ox, oy, targetOy;
        bool fitMode = true;

        readonly Dictionary<TileKey, Tile> tiles = new Dictionary<TileKey, Tile>();
        readonly Dictionary<int, Tile> previews = new Dictionary<int, Tile>();
        bool pumping;
        int generation;

        readonly Timer anim;
        readonly ImageAttributes clampEdges = new ImageAttributes();

        // mouse
        enum Drag { None, Pan, VBar, HBar }
        Drag drag = Drag.None;
        Point dragMouse;
        double dragStartO;
        int hoverBar; // 0 none, 1 vertical, 2 horizontal

        public event EventHandler ViewChanged;

        public PdfView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.Opaque | ControlStyles.Selectable, true);
            BackColor = Theme.ViewerBg;
            anim = new Timer();
            anim.Interval = 10;
            anim.Tick += AnimTick;
            clampEdges.SetWrapMode(WrapMode.TileFlipXY);
        }

        // ------------------------------------------------------------------ public API

        public PdfDoc Document { get { return doc; } }
        public bool HasDocument { get { return doc != null && doc.PageCount > 0; } }
        public int PageCount { get { return doc == null ? 0 : doc.PageCount; } }

        double Dpi { get { return Theme.DpiOf(this); } }
        double ActualSizeScale { get { return Dpi / 96.0; } }   // pixels per DIP at 100%
        public int ZoomPercent { get { return (int)Math.Round(scale / ActualSizeScale * 100); } }

        public void SetDocument(PdfDoc d)
        {
            anim.Stop();
            generation++;
            ClearTiles();
            if (doc != null) doc.Dispose();
            doc = d;

            int n = d == null ? 0 : d.PageCount;
            tops = new float[n];
            float y = Gap, maxW = 0;
            for (int i = 0; i < n; i++)
            {
                tops[i] = y;
                y += d.PageSizes[i].Height + Gap;
                maxW = Math.Max(maxW, d.PageSizes[i].Width);
            }
            docW = maxW + 2 * Gap;
            docH = y;

            if (n > 0)
            {
                fitMode = true;
                scale = FitScaleFor(0);
                oy = tops[0] - Gap;
                ox = 0;
                Clamp();
                targetOy = oy;
            }
            Changed();
        }

        public int CurrentPage
        {
            get
            {
                if (!HasDocument) return 0;
                int first, last;
                VisibleRange(out first, out last);
                double vTop = oy, vBot = oy + ViewH;
                int best = first;
                double bestVis = -1;
                for (int i = first; i <= last; i++)
                {
                    double vis = Math.Min(vBot, tops[i] + PageH(i)) - Math.Max(vTop, tops[i]);
                    if (vis > bestVis + 0.5) { bestVis = vis; best = i; }
                }
                return best;
            }
        }

        public void ZoomIn(Point? at) { Zoom(ZoomStep, at); }
        public void ZoomOut(Point? at) { Zoom(1 / ZoomStep, at); }

        public void ResetZoom()
        {
            if (!HasDocument) return;
            int cur = CurrentPage;
            anim.Stop();
            fitMode = true;
            scale = FitScaleFor(cur);
            oy = tops[cur] - Gap;
            Clamp();
            targetOy = oy;
            Changed();
        }

        public void ScrollLines(double lines)
        {
            // One "line" is 70 logical pixels, like a browser arrow-key step.
            ScrollByPixels(lines * 70 * ActualSizeScale);
        }

        public void ScrollPage(int dir)
        {
            ScrollByPixels(dir * ClientSize.Height * 0.9);
        }

        public void NextPage()
        {
            if (!HasDocument) return;
            GoToPage(Math.Min(CurrentPage + 1, PageCount - 1));
        }

        public void PreviousPage()
        {
            if (!HasDocument) return;
            int cur = CurrentPage;
            // Inside a page (its top scrolled out of view)? Go to its top first.
            bool topHidden = tops[cur] - Gap < AnimatedOy - 1 / scale;
            GoToPage(topHidden ? cur : Math.Max(cur - 1, 0));
        }

        public void FirstPage() { GoToPage(0); }

        public void LastPage()
        {
            if (!HasDocument) return;
            anim.Stop();
            oy = docH;
            Clamp();
            targetOy = oy;
            Changed();
        }

        public void GoToPage(int i)
        {
            if (!HasDocument) return;
            anim.Stop();
            oy = tops[i] - Gap;
            Clamp();
            targetOy = oy;
            Changed();
        }

        // ------------------------------------------------------------------ geometry

        double ViewW { get { return ClientSize.Width / scale; } }
        double ViewH { get { return ClientSize.Height / scale; } }
        float PageW(int i) { return doc.PageSizes[i].Width; }
        float PageH(int i) { return doc.PageSizes[i].Height; }
        float PageX(int i) { return (docW - PageW(i)) / 2; }
        double AnimatedOy { get { return anim.Enabled ? targetOy : oy; } }

        double FitScaleFor(int i)
        {
            double w = Math.Max(1, ClientSize.Width), h = Math.Max(1, ClientSize.Height);
            return Math.Min(w / (PageW(i) + 2 * Gap), h / (PageH(i) + 2 * Gap));
        }

        double MinScale { get { return Math.Min(0.1 * ActualSizeScale, HasDocument ? FitScaleFor(CurrentPage) : 1); } }
        double MaxScale { get { return 64 * ActualSizeScale; } }

        double ClampOy(double y)
        {
            double vh = ViewH;
            if (docH <= vh) return (docH - vh) / 2;
            return Math.Max(0, Math.Min(y, docH - vh));
        }

        void Clamp()
        {
            double vw = ViewW;
            if (docW <= vw) ox = (docW - vw) / 2;
            else ox = Math.Max(0, Math.Min(ox, docW - vw));
            oy = ClampOy(oy);
        }

        void VisibleRange(out int first, out int last)
        {
            int n = tops.Length;
            if (n == 0) { first = 0; last = -1; return; }
            double top = oy, bottom = oy + ViewH;
            int lo = 0, hi = n - 1;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (tops[mid] + PageH(mid) < top) lo = mid + 1; else hi = mid;
            }
            first = lo;
            last = first;
            while (last + 1 < n && tops[last + 1] <= bottom) last++;
        }

        // ------------------------------------------------------------------ view changes

        void Zoom(double factor, Point? at)
        {
            if (!HasDocument) return;
            double ns = Math.Max(MinScale, Math.Min(MaxScale, scale * factor));
            if (Math.Abs(ns - scale) < 1e-9) return;
            anim.Stop();
            Point m = at.HasValue ? at.Value : new Point(ClientSize.Width / 2, ClientSize.Height / 2);
            double dx = ox + m.X / scale, dy = oy + m.Y / scale;   // document point under the mouse
            scale = ns;
            ox = dx - m.X / scale;
            oy = dy - m.Y / scale;
            fitMode = false;
            Clamp();
            targetOy = oy;
            Changed();
        }

        void ScrollByPixels(double px)
        {
            if (!HasDocument) return;
            targetOy = ClampOy(AnimatedOy + px / scale);
            if (!anim.Enabled) anim.Start();
        }

        void AnimTick(object sender, EventArgs e)
        {
            double d = targetOy - oy;
            if (Math.Abs(d * scale) < 0.75) { oy = targetOy; anim.Stop(); }
            else oy += d * 0.38;
            Clamp();
            Changed();
        }

        void Changed()
        {
            Invalidate();
            Pump();
            var h = ViewChanged;
            if (h != null) h(this, EventArgs.Empty);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (!HasDocument || ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
            if (fitMode) scale = FitScaleFor(CurrentPage);
            Clamp();
            targetOy = ClampOy(targetOy);
            Changed();
        }

        // ------------------------------------------------------------------ tile geometry

        Size PagePx(int i, double s)
        {
            return new Size((int)Math.Ceiling(PageW(i) * s - 0.01), (int)Math.Ceiling(PageH(i) * s - 0.01));
        }

        /// <summary>Page rectangle on screen for a given vertical origin (pass oy for the current view).</summary>
        Rectangle PageScreen(int i, double viewOy)
        {
            var o = new Point((int)Math.Round((PageX(i) - ox) * scale), (int)Math.Round((tops[i] - viewOy) * scale));
            return new Rectangle(o, PagePx(i, scale));
        }

        Rectangle PageScreen(int i) { return PageScreen(i, oy); }

        /// <summary>Range of tiles of page i that intersect the viewport (grown by margin pixels).</summary>
        bool TileRange(int i, int margin, double viewOy, out int x0, out int y0, out int x1, out int y1)
        {
            x0 = y0 = x1 = y1 = 0;
            Rectangle ps = PageScreen(i, viewOy);
            Rectangle view = new Rectangle(Point.Empty, ClientSize);
            view.Inflate(margin, margin);
            Rectangle v = Rectangle.Intersect(ps, view);
            if (v.Width <= 0 || v.Height <= 0) return false;
            int lx = v.X - ps.X, ly = v.Y - ps.Y;
            x0 = lx / TilePx; y0 = ly / TilePx;
            x1 = (lx + v.Width - 1) / TilePx; y1 = (ly + v.Height - 1) / TilePx;
            return true;
        }

        Rectangle TileRect(int i, int tx, int ty)
        {
            Size p = PagePx(i, scale);
            int x = tx * TilePx, y = ty * TilePx;
            return new Rectangle(x, y, Math.Min(TilePx, p.Width - x), Math.Min(TilePx, p.Height - y));
        }

        double PreviewScale(int i)
        {
            return Math.Sqrt(PreviewPixels / (PageW(i) * (double)PageH(i)));
        }

        // ------------------------------------------------------------------ render scheduling

        Job TileJob(int i, int tx, int ty)
        {
            return new Job { Page = i, Scale = scale, Px = TileRect(i, tx, ty), Key = new TileKey(i, tx, ty, scale) };
        }

        /// <summary>The missing current-scale tile closest to the viewport centre, or null.</summary>
        Job MissingTile(int from, int to, int margin, double viewOy)
        {
            Job best = null;
            double bestD = double.MaxValue;
            var center = new PointF(ClientSize.Width / 2f, ClientSize.Height / 2f);
            for (int i = Math.Max(0, from); i <= Math.Min(PageCount - 1, to); i++)
            {
                int x0, y0, x1, y1;
                if (!TileRange(i, margin, viewOy, out x0, out y0, out x1, out y1)) continue;
                Rectangle ps = PageScreen(i, viewOy);
                for (int ty = y0; ty <= y1; ty++)
                    for (int tx = x0; tx <= x1; tx++)
                    {
                        if (tiles.ContainsKey(new TileKey(i, tx, ty, scale))) continue;
                        double cx = ps.X + tx * TilePx + TilePx / 2.0 - center.X;
                        double cy = ps.Y + ty * TilePx + TilePx / 2.0 - center.Y;
                        double dist = cx * cx + cy * cy;
                        if (dist < bestD) { bestD = dist; best = TileJob(i, tx, ty); }
                    }
            }
            return best;
        }

        Job NextJob()
        {
            if (!HasDocument || ClientSize.Width <= 0 || ClientSize.Height <= 0) return null;
            int first, last;
            VisibleRange(out first, out last);

            // 1. low-res previews of visible pages, so something shows at once
            for (int i = first; i <= last; i++)
                if (!previews.ContainsKey(i)) return new Job { Preview = true, Page = i, Scale = PreviewScale(i) };

            // 2. sharp tiles for the viewport
            Job j = MissingTile(first, last, 0, oy);
            Evict(first, last, j == null);
            if (j != null) return j;

            // 3. a margin around the viewport, for scrolling
            j = MissingTile(first - 1, last + 1, TilePx / 2, oy);
            if (j != null) return j;

            // 4. the next and previous page as they'd appear after a page jump, for instant paging
            int cur = CurrentPage;
            if (cur + 1 < PageCount)
            {
                j = MissingTile(cur + 1, cur + 1, 0, ClampOy(tops[cur + 1] - Gap));
                if (j != null) return j;
            }
            if (cur - 1 >= 0)
            {
                j = MissingTile(cur - 1, cur - 1, 0, ClampOy(tops[cur - 1] - Gap));
                if (j != null) return j;
            }

            // 5. previews of nearby pages, for fast scrolling
            for (int d = 1; d <= 2; d++)
            {
                if (last + d < PageCount && !previews.ContainsKey(last + d))
                    return new Job { Preview = true, Page = last + d, Scale = PreviewScale(last + d) };
                if (first - d >= 0 && !previews.ContainsKey(first - d))
                    return new Job { Preview = true, Page = first - d, Scale = PreviewScale(first - d) };
            }
            return null;
        }

        /// <summary>
        /// Drops previews and tiles far from the view, tiles of old zoom levels once the current level
        /// covers the screen, and the farthest tiles when over budget.
        /// </summary>
        void Evict(int first, int last, bool viewportComplete)
        {
            var drop = new List<int>();
            foreach (int k in previews.Keys) if (k < first - 3 || k > last + 3) drop.Add(k);
            foreach (int k in drop) { DisposeTile(previews[k]); previews.Remove(k); }

            long cur = BitConverter.DoubleToInt64Bits(scale);
            var center = new PointF(ClientSize.Width / 2f, ClientSize.Height / 2f);
            var keep = new List<KeyValuePair<TileKey, double>>();
            var dropKeys = new List<TileKey>();
            long pixels = 0;
            foreach (var kv in tiles)
            {
                TileKey k = kv.Key;
                bool stale = k.Scale != cur;
                if (k.Page < first - 1 || k.Page > last + 1 || (stale && viewportComplete)) { dropKeys.Add(k); continue; }
                Rectangle ps = PageScreen(k.Page);
                Tile t = kv.Value;
                double f = scale / t.Scale;
                double cx = ps.X + (t.Px.X + t.Px.Width / 2.0) * f - center.X;
                double cy = ps.Y + (t.Px.Y + t.Px.Height / 2.0) * f - center.Y;
                double dist = cx * cx + cy * cy + (stale ? 1e12 : 0);   // stale tiles go first
                keep.Add(new KeyValuePair<TileKey, double>(k, dist));
                pixels += (long)t.Px.Width * t.Px.Height;
            }
            if (pixels > TileBudgetPixels)
            {
                keep.Sort((a, b) => b.Value.CompareTo(a.Value));
                foreach (var kv in keep)
                {
                    if (pixels <= TileBudgetPixels) break;
                    Tile t = tiles[kv.Key];
                    pixels -= (long)t.Px.Width * t.Px.Height;
                    dropKeys.Add(kv.Key);
                }
            }
            foreach (TileKey k in dropKeys) { DisposeTile(tiles[k]); tiles.Remove(k); }
        }

        static void DisposeTile(Tile t)
        {
            if (t != null && t.Bmp != null) t.Bmp.Dispose();
        }

        void ClearTiles()
        {
            foreach (var t in tiles.Values) DisposeTile(t);
            foreach (var t in previews.Values) DisposeTile(t);
            tiles.Clear();
            previews.Clear();
        }

        /// <summary>Renders one tile at a time on a worker thread, always picking the most useful next job.</summary>
        async void Pump()
        {
            if (pumping) return;
            pumping = true;
            try
            {
                while (true)
                {
                    PdfDoc d = doc;
                    Job job = NextJob();
                    if (d == null || job == null) break;
                    int gen = generation;
                    Bitmap bmp = null;
                    try
                    {
                        if (job.Preview)
                            bmp = await Task.Run(() => d.Render(job.Page, job.Scale, RectangleF.Empty));
                        else
                        {
                            double s = job.Scale;
                            var src = new RectangleF((float)(job.Px.X / s), (float)(job.Px.Y / s),
                                                     (float)(job.Px.Width / s), (float)(job.Px.Height / s));
                            bmp = await Task.Run(() => d.RenderRegion(job.Page, src, job.Px.Width, job.Px.Height));
                        }
                    }
                    catch (Exception)
                    {
                        bmp = null; // a broken page gets a blank tile instead of retrying forever
                    }
                    if (gen != generation || IsDisposed)
                    {
                        if (bmp != null) bmp.Dispose();
                        if (IsDisposed) return;
                        continue;
                    }
                    if (job.Preview)
                    {
                        Tile old;
                        if (previews.TryGetValue(job.Page, out old)) DisposeTile(old);
                        Size full = bmp != null ? bmp.Size : PagePx(job.Page, job.Scale);
                        previews[job.Page] = new Tile { Bmp = bmp, Scale = job.Scale, Page = job.Page, Px = new Rectangle(Point.Empty, full) };
                        Invalidate(PageScreen(job.Page));
                    }
                    else
                    {
                        Tile old;
                        if (tiles.TryGetValue(job.Key, out old)) DisposeTile(old);
                        tiles[job.Key] = new Tile { Bmp = bmp, Scale = job.Scale, Page = job.Page, Px = job.Px };
                        if (job.Scale == scale)
                        {
                            Rectangle ps = PageScreen(job.Page);
                            Rectangle r = job.Px;
                            r.Offset(ps.Location);
                            r.Inflate(2, 2);
                            Invalidate(r);
                        }
                    }
                }
            }
            finally
            {
                pumping = false;
            }
        }

        // ------------------------------------------------------------------ painting

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Rectangle clip = e.ClipRectangle;
            using (var bg = new SolidBrush(Theme.ViewerBg)) g.FillRectangle(bg, clip);
            if (!HasDocument)
            {
                DrawEmptyState(g);
                return;
            }

            g.CompositingMode = CompositingMode.SourceCopy;
            g.CompositingQuality = CompositingQuality.HighSpeed;
            g.SmoothingMode = SmoothingMode.None;
            g.PixelOffsetMode = PixelOffsetMode.Half;

            int first, last;
            VisibleRange(out first, out last);
            for (int i = first; i <= last; i++)
            {
                Rectangle ps = PageScreen(i);
                Rectangle pv = Rectangle.Intersect(ps, clip);
                if (pv.Width <= 0 || pv.Height <= 0) continue;

                // Are all current-scale tiles for the visible part here? Then skip the placeholders.
                int x0, y0, x1, y1;
                bool complete = true;
                if (TileRange(i, 0, oy, out x0, out y0, out x1, out y1))
                    for (int ty = y0; ty <= y1 && complete; ty++)
                        for (int tx = x0; tx <= x1; tx++)
                            if (!tiles.ContainsKey(new TileKey(i, tx, ty, scale))) { complete = false; break; }

                if (!complete)
                {
                    Tile pre;
                    if (previews.TryGetValue(i, out pre) && pre.Bmp != null) DrawScaled(g, pre, ps, clip);
                    else g.FillRectangle(Brushes.White, pv);
                    foreach (Tile t in tiles.Values)
                        if (t.Page == i && t.Scale != scale && t.Bmp != null) DrawScaled(g, t, ps, clip);
                }
                else
                {
                    g.FillRectangle(Brushes.White, pv); // under any 1px seams between tiles
                }

                if (TileRange(i, 0, oy, out x0, out y0, out x1, out y1))
                    for (int ty = y0; ty <= y1; ty++)
                        for (int tx = x0; tx <= x1; tx++)
                        {
                            Tile t;
                            if (tiles.TryGetValue(new TileKey(i, tx, ty, scale), out t) && t.Bmp != null)
                                DrawExact(g, t, ps, clip);
                        }
            }

            g.CompositingMode = CompositingMode.SourceOver;
            DrawScrollBars(g);
        }

        /// <summary>1:1 copy of a current-scale tile, only the part inside the clip.</summary>
        static void DrawExact(Graphics g, Tile t, Rectangle page, Rectangle clip)
        {
            var full = new Rectangle(page.X + t.Px.X, page.Y + t.Px.Y, t.Bmp.Width, t.Bmp.Height);
            Rectangle vis = Rectangle.Intersect(full, clip);
            if (vis.Width <= 0 || vis.Height <= 0) return;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.DrawImage(t.Bmp, vis, vis.X - full.X, vis.Y - full.Y, vis.Width, vis.Height, GraphicsUnit.Pixel);
        }

        /// <summary>Scaled draw of a preview or an old-zoom tile while sharp tiles are on their way.</summary>
        void DrawScaled(Graphics g, Tile t, Rectangle page, Rectangle clip)
        {
            double f = scale / t.Scale;
            var d = new Rectangle(
                page.X + (int)Math.Round(t.Px.X * f), page.Y + (int)Math.Round(t.Px.Y * f),
                (int)Math.Round(t.Px.Width * f), (int)Math.Round(t.Px.Height * f));
            if (t.Px.X == 0 && t.Px.Y == 0 && t.Px.Width >= PagePx(t.Page, t.Scale).Width - 1) d.Size = page.Size;
            Rectangle v = Rectangle.Intersect(d, clip);
            if (v.Width <= 0 || v.Height <= 0 || d.Width <= 0 || d.Height <= 0) return;
            float kx = t.Bmp.Width / (float)d.Width, ky = t.Bmp.Height / (float)d.Height;
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.DrawImage(t.Bmp, v, (v.X - d.X) * kx, (v.Y - d.Y) * ky, v.Width * kx, v.Height * ky,
                        GraphicsUnit.Pixel, clampEdges);
        }

        // ------------------------------------------------------------------ scroll bars (drawn, thin, cyan)

        int Px(double logical) { return (int)Math.Round(logical * ActualSizeScale); }

        bool showScrollBars = true;

        /// <summary>Off in fullscreen, where only the PDF is shown.</summary>
        public bool ShowScrollBars
        {
            get { return showScrollBars; }
            set { showScrollBars = value; Invalidate(); }
        }

        bool HasVBar { get { return showScrollBars && HasDocument && docH > ViewH + 0.01; } }
        bool HasHBar { get { return showScrollBars && HasDocument && docW > ViewW + 0.01; } }

        Rectangle VTrack
        {
            get
            {
                int t = Px(12), m = Px(2);
                return new Rectangle(ClientSize.Width - t - m, m, t, ClientSize.Height - 2 * m - (HasHBar ? t + m : 0));
            }
        }

        Rectangle HTrack
        {
            get
            {
                int t = Px(12), m = Px(2);
                return new Rectangle(m, ClientSize.Height - t - m, ClientSize.Width - 2 * m - (HasVBar ? t + m : 0), t);
            }
        }

        Rectangle VThumb
        {
            get
            {
                Rectangle tr = VTrack;
                int len = Math.Max(Px(36), (int)(tr.Height * ViewH / docH));
                double f = (docH - ViewH) > 0 ? oy / (docH - ViewH) : 0;
                return new Rectangle(tr.X, tr.Y + (int)((tr.Height - len) * f), tr.Width, len);
            }
        }

        Rectangle HThumb
        {
            get
            {
                Rectangle tr = HTrack;
                int len = Math.Max(Px(36), (int)(tr.Width * ViewW / docW));
                double f = (docW - ViewW) > 0 ? ox / (docW - ViewW) : 0;
                return new Rectangle(tr.X + (int)((tr.Width - len) * f), tr.Y, len, tr.Height);
            }
        }

        void DrawScrollBars(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (HasVBar) DrawBar(g, VTrack, VThumb, true, hoverBar == 1 || drag == Drag.VBar);
            if (HasHBar) DrawBar(g, HTrack, HThumb, false, hoverBar == 2 || drag == Drag.HBar);
            g.SmoothingMode = SmoothingMode.None;
        }

        void DrawBar(Graphics g, Rectangle track, Rectangle thumb, bool vertical, bool hot)
        {
            if (hot)
                using (var b = new SolidBrush(Color.FromArgb(40, 255, 255, 255))) g.FillRectangle(b, track);
            // thin line when idle, full width when hovered
            Rectangle r = thumb;
            if (!hot)
            {
                int thin = Math.Max(2, Px(5));
                if (vertical) r = new Rectangle(thumb.Right - thin, thumb.Y, thin, thumb.Height);
                else r = new Rectangle(thumb.X, thumb.Bottom - thin, thumb.Width, thin);
            }
            using (var b = new SolidBrush(Color.FromArgb(hot ? 230 : 150, Theme.Accent))) g.FillRectangle(b, r);
        }

        // ------------------------------------------------------------------ mouse

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (!HasDocument || e.Button != MouseButtons.Left) return;
            anim.Stop();
            targetOy = oy;
            dragMouse = e.Location;
            if (HasVBar && VTrack.Contains(e.Location))
            {
                Rectangle th = VThumb;
                if (th.Contains(e.Location)) { drag = Drag.VBar; dragStartO = oy; }
                else ScrollPage(e.Y < th.Y ? -1 : 1);
            }
            else if (HasHBar && HTrack.Contains(e.Location))
            {
                Rectangle th = HThumb;
                if (th.Contains(e.Location)) { drag = Drag.HBar; dragStartO = ox; }
                else { ox += (e.X < th.X ? -1 : 1) * ViewW * 0.9; Clamp(); Changed(); }
            }
            else
            {
                drag = Drag.Pan;
                Cursor = Cursors.SizeAll;
            }
            Capture = true;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!HasDocument) return;
            switch (drag)
            {
                case Drag.Pan:
                    ox -= (e.X - dragMouse.X) / scale;
                    oy -= (e.Y - dragMouse.Y) / scale;
                    dragMouse = e.Location;
                    Clamp();
                    targetOy = oy;
                    Changed();
                    return;
                case Drag.VBar:
                {
                    Rectangle tr = VTrack, th = VThumb;
                    double room = tr.Height - th.Height;
                    if (room > 0) oy = dragStartO + (e.Y - dragMouse.Y) * (docH - ViewH) / room;
                    Clamp();
                    targetOy = oy;
                    Changed();
                    return;
                }
                case Drag.HBar:
                {
                    Rectangle tr = HTrack, th = HThumb;
                    double room = tr.Width - th.Width;
                    if (room > 0) ox = dragStartO + (e.X - dragMouse.X) * (docW - ViewW) / room;
                    Clamp();
                    Changed();
                    return;
                }
            }
            int hb = HasVBar && VTrack.Contains(e.Location) ? 1 : HasHBar && HTrack.Contains(e.Location) ? 2 : 0;
            if (hb != hoverBar) { hoverBar = hb; Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (drag != Drag.None)
            {
                drag = Drag.None;
                Capture = false;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverBar != 0) { hoverBar = 0; Invalidate(); }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!HasDocument) return;
            double notches = e.Delta / 120.0;
            if ((ModifierKeys & Keys.Control) != 0)
            {
                Zoom(Math.Pow(ZoomStep, notches), e.Location);
            }
            else if ((ModifierKeys & Keys.Shift) != 0)
            {
                ox -= notches * 100 * ActualSizeScale / scale;
                Clamp();
                Changed();
            }
            else
            {
                ScrollByPixels(-notches * 100 * ActualSizeScale);
            }
        }

        // ------------------------------------------------------------------ empty state

        void DrawEmptyState(Graphics g)
        {
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            var c = new Rectangle(Point.Empty, ClientSize);
            using (var big = Theme.UiFont(36))
            using (var small = Theme.UiFont(12))
            {
                Size s1 = TextRenderer.MeasureText(g, "PDF Power", big);
                int y = c.Height / 2 - s1.Height;
                TextRenderer.DrawText(g, "PDF Power", big, new Rectangle(0, y, c.Width, s1.Height), Theme.Accent,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, "Press Ctrl+O to open a PDF, or drop one here", small,
                    new Rectangle(0, y + s1.Height + Px(8), c.Width, s1.Height), Theme.TextDim,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                anim.Dispose();
                ClearTiles();
                if (doc != null) { doc.Dispose(); doc = null; }
                clampEdges.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

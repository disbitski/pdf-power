using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PdfPower
{
    sealed class MainForm : Form
    {
        readonly MenuStrip menu;
        readonly PdfView view;
        readonly StatusBar status;
        readonly ToolStripMenuItem printItem, fullscreenItem;
        Task<PdfDoc> pendingOpen;
        string pendingPath;

        bool fullscreen;
        FormWindowState savedState;
        Rectangle savedBounds;

        public MainForm(string path)
        {
            Text = "PDF Power";
            BackColor = Theme.Black;
            ForeColor = Theme.Text;
            Font = Theme.UiFont(10);
            KeyPreview = false;
            AllowDrop = true;
            StartPosition = FormStartPosition.CenterScreen;
            WindowState = FormWindowState.Maximized;
            LoadIcon();

            // Start loading the file right away, in parallel with building the window.
            if (!string.IsNullOrEmpty(path))
            {
                pendingPath = path;
                pendingOpen = Task.Run(() => PdfDoc.Open(path, null));
            }

            view = new PdfView();
            view.Dock = DockStyle.Fill;
            view.ViewChanged += (s, e) => UpdateStatus();
            view.AllowDrop = true;
            view.DragEnter += (s, e) => OnDragEnter(e);
            view.DragDrop += (s, e) => OnDragDrop(e);

            status = new StatusBar();
            status.Dock = DockStyle.Bottom;

            menu = new MenuStrip();
            menu.Renderer = new DarkMenuRenderer();
            menu.BackColor = Theme.Black;
            menu.ForeColor = Theme.Text;
            menu.Font = Theme.UiFont(10);
            menu.Padding = new Padding(4, 2, 0, 2);

            var file = MenuHeader("&File");
            Add(file, "&Open...", "Ctrl+O", OpenDialog);
            printItem = Add(file, "&Print...", "Ctrl+P", Print);
            file.DropDownItems.Add(new ToolStripSeparator());
            Add(file, "&Quit", "Ctrl+Q", Close);

            var v = MenuHeader("&View");
            fullscreenItem = Add(v, "&Fullscreen", "F", ToggleFullscreen);
            v.DropDownItems.Add(new ToolStripSeparator());
            Add(v, "&Zoom In", "Z", () => view.ZoomIn(MouseInView()));
            Add(v, "Zoom &Out", "-", () => view.ZoomOut(MouseInView()));
            Add(v, "&Reset Zoom", "Shift+Z", view.ResetZoom);
            v.DropDownItems.Add(new ToolStripSeparator());
            Add(v, "Scroll &Up", "Up", () => view.ScrollLines(-1));
            Add(v, "Scroll &Down", "Down", () => view.ScrollLines(1));
            Add(v, "&Next Page", "Right", view.NextPage);
            Add(v, "Pre&vious Page", "Left", view.PreviousPage);
            Add(v, "F&irst Page", "Home", view.FirstPage);
            Add(v, "&Last Page", "End", view.LastPage);

            menu.Items.Add(file);
            menu.Items.Add(v);

            // Dock order: the fill control is added first so the menu and status bar claim their edges.
            Controls.Add(view);
            Controls.Add(status);
            Controls.Add(menu);
            MainMenuStrip = menu;

            UpdateStatus();
        }

        // ------------------------------------------------------------------ menu helpers

        ToolStripMenuItem MenuHeader(string text)
        {
            var item = new ToolStripMenuItem(text);
            item.ForeColor = Theme.Text;
            var dd = (ToolStripDropDownMenu)item.DropDown;
            dd.ShowImageMargin = false;
            dd.BackColor = Theme.Surface;
            dd.Font = Theme.UiFont(10);
            return item;
        }

        ToolStripMenuItem Add(ToolStripMenuItem parent, string text, string keys, Action action)
        {
            var item = new ToolStripMenuItem(text);
            // Shortcuts are handled in ProcessCmdKey (WinForms can't bind plain letters), so only display them.
            item.ShortcutKeyDisplayString = keys;
            item.ForeColor = Theme.Text;
            item.Padding = new Padding(4, 3, 4, 3);
            item.Click += (s, e) => action();
            parent.DropDownItems.Add(item);
            return item;
        }

        Point? MouseInView()
        {
            Point p = view.PointToClient(Cursor.Position);
            return view.ClientRectangle.Contains(p) ? p : (Point?)null;
        }

        // ------------------------------------------------------------------ keys

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            switch (keyData)
            {
                case Keys.F: ToggleFullscreen(); return true;
                case Keys.Escape: if (fullscreen) { ToggleFullscreen(); return true; } break;
                case Keys.Z: view.ZoomIn(MouseInView()); return true;
                case Keys.Shift | Keys.Z: view.ResetZoom(); return true;
                case Keys.OemMinus:
                case Keys.Subtract: view.ZoomOut(MouseInView()); return true;
                case Keys.Oemplus:
                case Keys.Add: view.ZoomIn(MouseInView()); return true;
                case Keys.Up: view.ScrollLines(-1); return true;
                case Keys.Down: view.ScrollLines(1); return true;
                case Keys.Right: view.NextPage(); return true;
                case Keys.Left: view.PreviousPage(); return true;
                case Keys.PageUp:
                case Keys.Shift | Keys.Space: view.ScrollPage(-1); return true;
                case Keys.PageDown:
                case Keys.Space: view.ScrollPage(1); return true;
                case Keys.Home: view.FirstPage(); return true;
                case Keys.End: view.LastPage(); return true;
                case Keys.Control | Keys.O: OpenDialog(); return true;
                case Keys.Control | Keys.P: Print(); return true;
                case Keys.Control | Keys.Q:
                case Keys.Control | Keys.W: Close(); return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ------------------------------------------------------------------ open

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.ApplyDarkTitleBar(Handle);
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            view.Focus();
            if (pendingOpen != null)
            {
                Task<PdfDoc> t = pendingOpen;
                pendingOpen = null;
                await FinishOpen(pendingPath, t);
            }
        }

        void OpenDialog()
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "Open PDF";
                dlg.Filter = "PDF documents (*.pdf)|*.pdf|All files (*.*)|*.*";
                if (view.Document != null) dlg.InitialDirectory = Path.GetDirectoryName(view.Document.FilePath);
                if (dlg.ShowDialog(this) == DialogResult.OK) OpenFile(dlg.FileName);
            }
        }

        async void OpenFile(string path)
        {
            await FinishOpen(path, Task.Run(() => PdfDoc.Open(path, null)));
        }

        async Task FinishOpen(string path, Task<PdfDoc> first)
        {
            Task<PdfDoc> attempt = first;
            bool askedBefore = false;
            while (true)
            {
                try
                {
                    PdfDoc d = await attempt;
                    view.SetDocument(d);
                    Text = d.FileName + " - PDF Power";
                    view.Focus();
                    UpdateStatus();
                    return;
                }
                catch (Exception ex)
                {
                    if (ex.HResult == PdfDoc.WrongPasswordHResult)
                    {
                        string pw = PasswordDialog.Ask(this, Path.GetFileName(path), askedBefore);
                        if (pw == null) return;
                        askedBefore = true;
                        attempt = Task.Run(() => PdfDoc.Open(path, pw));
                        continue;
                    }
                    MessageBox.Show(this, "Could not open \"" + Path.GetFileName(path) + "\".\n\n" + ex.Message,
                        "PDF Power", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }
        }

        protected override void OnDragEnter(DragEventArgs e)
        {
            base.OnDragEnter(e);
            if (DroppedPdf(e) != null) e.Effect = DragDropEffects.Copy;
        }

        protected override void OnDragDrop(DragEventArgs e)
        {
            base.OnDragDrop(e);
            string p = DroppedPdf(e);
            if (p != null) { Activate(); OpenFile(p); }
        }

        static string DroppedPdf(DragEventArgs e)
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            return files != null && files.Length > 0 && File.Exists(files[0]) ? files[0] : null;
        }

        // ------------------------------------------------------------------ fullscreen

        void ToggleFullscreen()
        {
            SuspendLayout();
            if (!fullscreen)
            {
                savedState = WindowState;
                savedBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                Rectangle screen = Screen.FromControl(this).Bounds;
                menu.Visible = false;
                status.Visible = false;
                view.ShowScrollBars = false;
                FormBorderStyle = FormBorderStyle.None;
                WindowState = FormWindowState.Normal;
                Bounds = screen;
                fullscreen = true;
            }
            else
            {
                FormBorderStyle = FormBorderStyle.Sizable;
                menu.Visible = true;
                status.Visible = true;
                view.ShowScrollBars = true;
                Bounds = savedBounds;
                WindowState = savedState;
                fullscreen = false;
            }
            fullscreenItem.Checked = fullscreen;
            ResumeLayout(true);
            view.Focus();
        }

        // ------------------------------------------------------------------ status

        void UpdateStatus()
        {
            bool has = view.HasDocument;
            printItem.Enabled = has;
            if (!has)
            {
                status.Left_ = "";
                status.Right_ = "";
            }
            else
            {
                status.Left_ = view.Document.FileName;
                status.Right_ = "Page " + (view.CurrentPage + 1) + " of " + view.PageCount + "     " + view.ZoomPercent + "%";
            }
            status.Invalidate();
        }

        // ------------------------------------------------------------------ print

        void Print()
        {
            PdfDoc d = view.Document;
            if (d == null || d.PageCount == 0) return;

            using (var pd = new PrintDocument())
            using (var dlg = new PrintDialog())
            {
                pd.DocumentName = d.FileName;
                pd.PrinterSettings.MinimumPage = 1;
                pd.PrinterSettings.MaximumPage = d.PageCount;
                pd.PrinterSettings.FromPage = 1;
                pd.PrinterSettings.ToPage = d.PageCount;
                dlg.Document = pd;
                dlg.UseEXDialog = true;
                dlg.AllowSomePages = true;
                dlg.AllowCurrentPage = true;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                List<int> pages = PdfPrinter.PagesFor(pd.PrinterSettings, d.PageCount, view.CurrentPage);
                if (pages.Count == 0) return;
                PdfPrinter.Attach(pd, d, pages);

                try
                {
                    Cursor = Cursors.WaitCursor;
                    pd.Print();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Printing failed.\n\n" + ex.Message, "PDF Power",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                finally
                {
                    Cursor = Cursors.Default;
                }
            }
        }

        // ------------------------------------------------------------------ misc

        void LoadIcon()
        {
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("PdfPower.app.ico"))
                {
                    if (s == null) return;
                    int big = Math.Max(32, SystemInformation.IconSize.Width);
                    Icon = new Icon(s, big, big);
                }
            }
            catch { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && pendingOpen != null)
            {
                Task<PdfDoc> t = pendingOpen;
                t.ContinueWith(x => { if (x.Status == TaskStatus.RanToCompletion) x.Result.Dispose(); });
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>One-line status bar: file name on the left, page and zoom on the right.</summary>
    sealed class StatusBar : Control
    {
        public string Left_ = "";
        public string Right_ = "";

        public StatusBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            BackColor = Theme.Black;
            Font = Theme.UiFont(9);
            Height = TextRenderer.MeasureText("Ag", Font).Height + 10;
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            Height = TextRenderer.MeasureText("Ag", Font).Height + 10;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.Black);
            using (var pen = new Pen(Theme.Separator)) g.DrawLine(pen, 0, 0, Width, 0);
            int pad = Height / 2;
            var r = new Rectangle(pad, 0, Width - 2 * pad, Height);
            int rightW = TextRenderer.MeasureText(g, Right_, Font).Width;
            var left = new Rectangle(pad, 0, Math.Max(0, r.Width - rightW - 2 * pad), Height);
            TextRenderer.DrawText(g, Left_, Font, left, Theme.TextDim,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, Right_, Font, r, Theme.Accent,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }
}

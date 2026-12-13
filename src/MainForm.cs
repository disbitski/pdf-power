using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PdfPower
{
    sealed class MainForm : Form
    {
        readonly MenuStrip menu;
        readonly PdfView view;
        readonly StatusBar status;
        readonly ToolStripMenuItem printItem, fullscreenItem, thumbsItem, sheetItem, forgetItem;
        bool busy;            // generating thumbnails or a cover sheet
        string busyText;      // progress shown in the status bar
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
            thumbsItem = Submenu(file, "Generate &Thumbnails");
            Add(thumbsItem, "For a &Folder...", "", GenerateThumbnailsForFolder);
            Add(thumbsItem, "For &Files...", "", GenerateThumbnailsForFiles);
            sheetItem = Add(file, "Create &Cover Sheet...", "", CreateCoverSheet);
            forgetItem = Add(file, "Forget Saved &Passwords...", "", ForgetPasswords);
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

        ToolStripMenuItem Submenu(ToolStripMenuItem parent, string text)
        {
            ToolStripMenuItem item = MenuHeader(text);
            item.Padding = new Padding(4, 3, 4, 3);
            item.DropDown.Renderer = menu.Renderer;
            parent.DropDownItems.Add(item);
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
            bool askedBefore = false, triedSaved = false;
            string password = null;
            while (true)
            {
                try
                {
                    PdfDoc d = await attempt;
                    view.SetDocument(d);
                    Text = d.FileName + " - PDF Power";
                    // Remember a typed password (so the cover can show in Explorer), then give File Explorer
                    // this PDF's cover thumbnail if it doesn't have one yet.
                    string toSave = askedBefore ? password : null;
                    string file = d.FilePath;
                    ExplorerThumbnails.RunInBackground(() =>
                    {
                        if (toSave != null) PasswordStore.SaveForFile(file, toSave);
                        if (ExplorerThumbnails.HandlerInstalled) ExplorerThumbnails.Ensure(file);
                    });
                    view.Focus();
                    UpdateStatus();
                    return;
                }
                catch (Exception ex)
                {
                    if (ex.HResult == PdfDoc.WrongPasswordHResult)
                    {
                        string pw = null;
                        if (!triedSaved)
                        {
                            triedSaved = true;
                            pw = PasswordStore.LookupFile(path); // reads 128 KB, fast enough here
                        }
                        if (pw == null)
                        {
                            pw = PasswordDialog.Ask(this, Path.GetFileName(path), askedBefore);
                            if (pw == null) return;
                            askedBefore = true;
                        }
                        password = pw;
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
            forgetItem.Enabled = PasswordStore.Count > 0;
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
            if (busyText != null) status.Left_ = busyText;
            status.Invalidate();
        }

        // ------------------------------------------------------------------ thumbnails and cover sheets

        string CurrentFolder()
        {
            return view.Document != null ? Path.GetDirectoryName(view.Document.FilePath) : null;
        }

        void GenerateThumbnailsForFolder()
        {
            if (!CheckThumbnailHandler()) return;
            string folder = FolderPicker.Pick(Handle, "Generate thumbnails for every PDF in a folder and its subfolders", CurrentFolder());
            if (folder != null) GenerateThumbnails(() => ExplorerThumbnails.PdfsIn(folder));
        }

        void GenerateThumbnailsForFiles()
        {
            if (!CheckThumbnailHandler()) return;
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "Generate thumbnails for PDFs";
                dlg.Filter = "PDF documents (*.pdf)|*.pdf";
                dlg.Multiselect = true;
                if (CurrentFolder() != null) dlg.InitialDirectory = CurrentFolder();
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                var files = new List<string>(dlg.FileNames);
                GenerateThumbnails(() => files);
            }
        }

        bool CheckThumbnailHandler()
        {
            if (ExplorerThumbnails.HandlerInstalled) return true;
            MessageBox.Show(this, "File Explorer thumbnails need PDF Power to be installed.\n\nRun Install.cmd in the PDF Power folder, then try again.",
                "PDF Power", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        void GenerateThumbnails(Func<List<string>> findFiles)
        {
            RunInBackground(progress =>
            {
                progress("Finding PDFs...");
                List<string> files = findFiles();
                var failed = new List<string>();
                for (int i = 0; i < files.Count; i++)
                {
                    progress("Generating thumbnails: " + (i + 1) + " of " + files.Count);
                    if (!ExplorerThumbnails.Ensure(files[i])) failed.Add(Path.GetFileName(files[i]));
                }
                OnUi(() =>
                {
                    string msg;
                    if (files.Count == 0) msg = "No PDFs found.";
                    else
                    {
                        msg = "Cover thumbnails are ready for " + (files.Count - failed.Count) + " of " + files.Count + " PDFs.\n\n" +
                              "File Explorer shows them in Medium icons view or larger. If the folder is already open, press F5.";
                        if (failed.Count > 0) msg += "\n\nNo cover for these (password-protected or damaged):\n" + NameList(failed) +
                            "\n\nTo give a password-protected PDF its cover, open it once in PDF Power and enter the password.";
                    }
                    MessageBox.Show(this, msg, "PDF Power", MessageBoxButtons.OK, MessageBoxIcon.Information);
                });
            });
        }

        void CreateCoverSheet()
        {
            string folder = FolderPicker.Pick(Handle, "Create a cover sheet of every PDF in a folder", CurrentFolder());
            if (folder == null) return;
            List<string> files;
            try { files = CoverSheet.PdfsIn(folder); }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not read the folder.\n\n" + ex.Message, "PDF Power", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (files.Count == 0)
            {
                MessageBox.Show(this, "There are no PDFs in that folder.", "PDF Power", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string title = Path.GetFileName(folder.TrimEnd('\\'));
            if (string.IsNullOrEmpty(title)) title = folder;
            string target;
            using (var dlg = new SaveFileDialog())
            {
                dlg.Title = "Save cover sheet";
                dlg.Filter = "JPEG image (*.jpg)|*.jpg|PNG image (*.png)|*.png";
                dlg.InitialDirectory = folder;
                dlg.FileName = title + " covers.jpg";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                target = dlg.FileName;
            }

            RunInBackground(progress =>
            {
                int cellW = CoverSheet.CellWidthFor(files.Count);
                var covers = new List<CoverSheet.Cover>();
                try
                {
                    for (int i = 0; i < files.Count; i++)
                    {
                        progress("Cover sheet: reading " + (i + 1) + " of " + files.Count);
                        covers.Add(CoverSheet.Load(files[i], cellW, AskPasswordOnUi));
                    }
                    progress("Cover sheet: saving...");
                    CoverSheet.Save(covers, title, cellW, target);
                }
                finally
                {
                    foreach (CoverSheet.Cover c in covers) c.Dispose();
                }
                OnUi(() =>
                {
                    if (MessageBox.Show(this, "Saved a cover sheet of " + files.Count + " PDFs to\n" + target + "\n\nOpen it now?",
                            "PDF Power", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                    {
                        try { Process.Start(target); } catch { }
                    }
                });
            });
        }

        void ForgetPasswords()
        {
            int n = PasswordStore.Count;
            if (n == 0) return;
            if (MessageBox.Show(this, "Forget the " + (n == 1 ? "password" : n + " passwords") + " PDF Power saved for password-protected PDFs?\n\n" +
                    "You'll be asked again the next time you open them. Covers File Explorer already shows stay until the file changes.",
                    "PDF Power", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            PasswordStore.ForgetAll();
            UpdateStatus();
        }

        string AskPasswordOnUi(string fileName, bool retry)
        {
            string pw = null;
            OnUi(() => pw = PasswordDialog.Ask(this, fileName, retry));
            return pw;
        }

        static string NameList(List<string> names)
        {
            const int Max = 10;
            string s = string.Join("\n", names.GetRange(0, Math.Min(Max, names.Count)));
            if (names.Count > Max) s += "\n...and " + (names.Count - Max) + " more";
            return s;
        }

        /// <summary>Runs work on a background STA thread (shell COM needs one), with progress shown in the status bar.</summary>
        void RunInBackground(Action<Action<string>> work)
        {
            if (busy) return;
            busy = true;
            thumbsItem.Enabled = sheetItem.Enabled = false;
            Action<string> progress = text => OnUi(() => { busyText = text; UpdateStatus(); });
            var t = new Thread(() =>
            {
                try
                {
                    work(progress);
                }
                catch (Exception ex)
                {
                    OnUi(() => MessageBox.Show(this, ex.Message, "PDF Power", MessageBoxButtons.OK, MessageBoxIcon.Warning));
                }
                finally
                {
                    OnUi(() =>
                    {
                        busy = false;
                        busyText = null;
                        thumbsItem.Enabled = sheetItem.Enabled = true;
                        UpdateStatus();
                    });
                }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
        }

        void OnUi(Action a)
        {
            try
            {
                if (!IsDisposed && IsHandleCreated) Invoke(a);
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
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

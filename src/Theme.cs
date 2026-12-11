using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PdfPower
{
    /// <summary>Black and cyan.</summary>
    static class Theme
    {
        public static readonly Color Accent = Color.FromArgb(0, 229, 255);      // cyan
        public static readonly Color AccentDim = Color.FromArgb(0, 150, 168);
        public static readonly Color Black = Color.FromArgb(0, 0, 0);
        public static readonly Color ViewerBg = Color.FromArgb(10, 10, 10);
        public static readonly Color Surface = Color.FromArgb(16, 16, 16);
        public static readonly Color Hover = Color.FromArgb(0, 52, 60);
        public static readonly Color Separator = Color.FromArgb(0, 70, 80);
        public static readonly Color Text = Color.FromArgb(230, 230, 230);
        public static readonly Color TextDim = Color.FromArgb(140, 140, 140);

        public static Font UiFont(float points)
        {
            return new Font("Segoe UI", points, FontStyle.Regular, GraphicsUnit.Point);
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [DllImport("user32.dll")]
        static extern uint GetDpiForWindow(IntPtr hwnd);

        public static int DpiOf(Control c)
        {
            try
            {
                if (c.IsHandleCreated)
                {
                    uint d = GetDpiForWindow(c.Handle);
                    if (d > 0) return (int)d;
                }
            }
            catch (EntryPointNotFoundException) { }
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) return (int)g.DpiX;
        }

        /// <summary>Dark title bar with a cyan caption text and border (Windows 11).</summary>
        public static void ApplyDarkTitleBar(IntPtr hwnd)
        {
            int on = 1;
            DwmSetWindowAttribute(hwnd, 20, ref on, 4);           // DWMWA_USE_IMMERSIVE_DARK_MODE
            int caption = ToColorRef(Black);
            DwmSetWindowAttribute(hwnd, 35, ref caption, 4);      // DWMWA_CAPTION_COLOR
            int text = ToColorRef(Accent);
            DwmSetWindowAttribute(hwnd, 36, ref text, 4);         // DWMWA_TEXT_COLOR
            int border = ToColorRef(AccentDim);
            DwmSetWindowAttribute(hwnd, 34, ref border, 4);       // DWMWA_BORDER_COLOR
        }

        static int ToColorRef(Color c)
        {
            return c.R | (c.G << 8) | (c.B << 16);
        }
    }

    sealed class DarkColorTable : ProfessionalColorTable
    {
        public override Color MenuStripGradientBegin { get { return Theme.Black; } }
        public override Color MenuStripGradientEnd { get { return Theme.Black; } }
        public override Color ToolStripDropDownBackground { get { return Theme.Surface; } }
        public override Color ImageMarginGradientBegin { get { return Theme.Surface; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.Surface; } }
        public override Color ImageMarginGradientEnd { get { return Theme.Surface; } }
        public override Color MenuBorder { get { return Theme.AccentDim; } }
        public override Color MenuItemBorder { get { return Theme.Accent; } }
        public override Color MenuItemSelected { get { return Theme.Hover; } }
        public override Color MenuItemSelectedGradientBegin { get { return Theme.Hover; } }
        public override Color MenuItemSelectedGradientEnd { get { return Theme.Hover; } }
        public override Color MenuItemPressedGradientBegin { get { return Theme.Surface; } }
        public override Color MenuItemPressedGradientMiddle { get { return Theme.Surface; } }
        public override Color MenuItemPressedGradientEnd { get { return Theme.Surface; } }
        public override Color SeparatorDark { get { return Theme.Separator; } }
        public override Color SeparatorLight { get { return Theme.Surface; } }
        public override Color CheckBackground { get { return Theme.Hover; } }
        public override Color CheckSelectedBackground { get { return Theme.Hover; } }
        public override Color CheckPressedBackground { get { return Theme.Hover; } }
    }

    sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColorTable())
        {
            RoundedEdges = false;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            var mi = e.Item as ToolStripMenuItem;
            bool isShortcut = mi != null && !string.IsNullOrEmpty(mi.ShortcutKeyDisplayString)
                              && e.Text == mi.ShortcutKeyDisplayString && e.Text != mi.Text;
            bool hot = e.Item.Selected || e.Item.Pressed;
            if (!e.Item.Enabled) e.TextColor = Theme.TextDim;
            else if (isShortcut) e.TextColor = hot ? Theme.Accent : Theme.AccentDim;
            else e.TextColor = hot ? Theme.Accent : Theme.Text;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Theme.Accent;
            base.OnRenderArrow(e);
        }
    }
}

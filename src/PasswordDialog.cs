using System;
using System.Drawing;
using System.Windows.Forms;

namespace PdfPower
{
    /// <summary>Small dark prompt for password-protected PDFs.</summary>
    sealed class PasswordDialog : Form
    {
        readonly TextBox box;

        PasswordDialog(string fileName, bool retry, int dpi)
        {
            Func<int, int> px = v => (int)Math.Round(v * dpi / 96.0);
            Text = "Password required";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Surface;
            ForeColor = Theme.Text;
            Font = Theme.UiFont(10);
            ClientSize = new Size(px(420), px(150));

            var label = new Label();
            label.Text = (retry ? "Wrong password. " : "") + "\"" + fileName + "\" is protected. Enter its password:";
            label.ForeColor = retry ? Theme.Accent : Theme.Text;
            label.AutoEllipsis = true;
            label.SetBounds(px(16), px(14), px(388), px(40));

            box = new TextBox();
            box.UseSystemPasswordChar = true;
            box.BackColor = Theme.Black;
            box.ForeColor = Theme.Text;
            box.BorderStyle = BorderStyle.FixedSingle;
            box.SetBounds(px(16), px(58), px(388), px(28));

            var ok = MakeButton("Open", DialogResult.OK);
            ok.SetBounds(px(212), px(104), px(92), px(32));
            var cancel = MakeButton("Cancel", DialogResult.Cancel);
            cancel.SetBounds(px(312), px(104), px(92), px(32));

            Controls.Add(label);
            Controls.Add(box);
            Controls.Add(ok);
            Controls.Add(cancel);
            AcceptButton = ok;
            CancelButton = cancel;
        }

        static Button MakeButton(string text, DialogResult result)
        {
            var b = new Button();
            b.Text = text;
            b.DialogResult = result;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = Theme.Accent;
            b.FlatAppearance.MouseOverBackColor = Theme.Hover;
            b.BackColor = Theme.Black;
            b.ForeColor = Theme.Accent;
            return b;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.ApplyDarkTitleBar(Handle);
        }

        /// <summary>Returns the password, or null if cancelled.</summary>
        public static string Ask(IWin32Window owner, string fileName, bool retry)
        {
            var c = owner as Control;
            int dpi = c != null ? Theme.DpiOf(c) : 96;
            using (var d = new PasswordDialog(fileName, retry, dpi))
            {
                return d.ShowDialog(owner) == DialogResult.OK ? d.box.Text : null;
            }
        }
    }
}

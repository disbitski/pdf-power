using System;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("PDF Power")]
[assembly: AssemblyDescription("Fast, lightweight PDF viewer")]
[assembly: AssemblyProduct("PDF Power")]
[assembly: AssemblyCompany("PDF Power")]
[assembly: AssemblyCopyright("")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace PdfPower
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            // Per-monitor DPI awareness comes from app.manifest, so pages render at full 4K sharpness.
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string path = null;
            foreach (string a in args)
            {
                if (!a.StartsWith("-")) { path = a; break; }
            }
            Application.Run(new MainForm(path));
        }
    }
}

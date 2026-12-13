using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

[assembly: AssemblyTitle("PDF Power Thumbnails")]
[assembly: AssemblyDescription("Shows PDF cover pages as thumbnails in File Explorer")]
[assembly: AssemblyProduct("PDF Power")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
[assembly: ComVisible(false)]

namespace PdfPower.Thumbnails
{
    [ComImport, ComVisible(true), Guid("b824b49d-22ac-4161-ac8a-9916e8fa3f7f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IInitializeWithStream
    {
        void Initialize(IStream stream, uint grfMode);
    }

    [ComImport, ComVisible(true), Guid("e357fccd-a995-4576-b01f-234630154e96"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IThumbnailProvider
    {
        void GetThumbnail(uint cx, out IntPtr hbmp, out int alphaType);
    }

    /// <summary>
    /// File Explorer thumbnail handler for .pdf: draws the cover (page 1) with PDFium. Explorer runs it in its
    /// isolated thumbnail process and hands it a read-only stream, so the PDF itself is never changed.
    /// </summary>
    [ComVisible(true), Guid(ThumbnailProvider.Clsid), ClassInterface(ClassInterfaceType.None), ProgId("PDFPower.ThumbnailProvider")]
    public sealed class ThumbnailProvider : IInitializeWithStream, IThumbnailProvider
    {
        public const string Clsid = "8E8824D5-31F8-4E62-906D-F885D40F8DA6";
        const int E_FAIL = unchecked((int)0x80004005);
        const int E_UNEXPECTED = unchecked((int)0x8000FFFF);
        const int ERROR_ALREADY_INITIALIZED = unchecked((int)0x800704DF);
        const int WTSAT_RGB = 1;

        IStream stream;

        public void Initialize(IStream s, uint grfMode)
        {
            if (stream != null) throw new COMException("Already initialized.", ERROR_ALREADY_INITIALIZED);
            stream = s;
        }

        public void GetThumbnail(uint cx, out IntPtr hbmp, out int alphaType)
        {
            hbmp = IntPtr.Zero;
            alphaType = WTSAT_RGB;
            if (stream == null) throw new COMException("Not initialized.", E_UNEXPECTED);
            try
            {
                hbmp = CoverRenderer.Render(stream, (int)Math.Max(16, Math.Min(cx, 4096)));
            }
            finally
            {
                Marshal.ReleaseComObject(stream);
                stream = null;
            }
            // No cover (password-protected or damaged file): Explorer falls back to the icon.
            if (hbmp == IntPtr.Zero) throw new COMException("No thumbnail.", E_FAIL);
        }
    }

    static class CoverRenderer
    {
        static readonly object Lock = new object(); // PDFium is not thread-safe; Explorer may ask on several threads
        static bool ready;

        /// <summary>Renders page 1 to fit a size x size box. Returns an HBITMAP, or zero if the PDF can't be read.</summary>
        public static IntPtr Render(IStream stream, int size)
        {
            System.Runtime.InteropServices.ComTypes.STATSTG st;
            stream.Stat(out st, 1 /* STATFLAG_NONAME */);
            if (st.cbSize <= 0 || st.cbSize > uint.MaxValue) return IntPtr.Zero;

            var reader = new StreamReader(stream);
            PdfiumNative.GetBlockFn getBlock = reader.GetBlock;
            var access = new PdfiumNative.FileAccess
            {
                FileLen = (uint)st.cbSize,
                GetBlock = Marshal.GetFunctionPointerForDelegate(getBlock),
                Param = IntPtr.Zero
            };

            lock (Lock)
            {
                EnsurePdfium();
                IntPtr doc = PdfiumNative.FPDF_LoadCustomDocument(ref access, null);
                if (doc == IntPtr.Zero && PdfiumNative.FPDF_GetLastError() == 4 /* FPDF_ERR_PASSWORD */)
                {
                    // Password-protected: use the password saved when the PDF was unlocked in PDF Power, if any.
                    string password = null;
                    try { password = PasswordStore.Lookup(PasswordStore.Fingerprint(st.cbSize, reader.ReadExact)); }
                    catch { }
                    if (password != null)
                        doc = PdfiumNative.FPDF_LoadCustomDocument(ref access, System.Text.Encoding.UTF8.GetBytes(password + "\0"));
                }
                if (doc == IntPtr.Zero) return IntPtr.Zero;
                try
                {
                    if (PdfiumNative.FPDF_GetPageCount(doc) < 1) return IntPtr.Zero;
                    PdfiumNative.SizeF ps;
                    if (PdfiumNative.FPDF_GetPageSizeByIndexF(doc, 0, out ps) == 0 || ps.Width <= 0 || ps.Height <= 0) return IntPtr.Zero;
                    double k = size / (double)Math.Max(ps.Width, ps.Height);
                    int w = Math.Max(1, (int)Math.Round(ps.Width * k));
                    int h = Math.Max(1, (int)Math.Round(ps.Height * k));

                    IntPtr page = PdfiumNative.FPDF_LoadPage(doc, 0);
                    if (page == IntPtr.Zero) return IntPtr.Zero;
                    try
                    {
                        return RenderPage(page, w, h);
                    }
                    finally
                    {
                        PdfiumNative.FPDF_ClosePage(page);
                    }
                }
                finally
                {
                    PdfiumNative.FPDF_CloseDocument(doc);
                    GC.KeepAlive(getBlock);
                    reader.Dispose();
                }
            }
        }

        static IntPtr RenderPage(IntPtr page, int w, int h)
        {
            var bi = new BITMAPINFOHEADER
            {
                biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER)),
                biWidth = w,
                biHeight = -h, // top-down rows, the layout PDFium writes
                biPlanes = 1,
                biBitCount = 32
            };
            IntPtr bits;
            IntPtr hbmp = CreateDIBSection(IntPtr.Zero, ref bi, 0, out bits, IntPtr.Zero, 0);
            if (hbmp == IntPtr.Zero) return IntPtr.Zero;

            IntPtr fb = PdfiumNative.FPDFBitmap_CreateEx(w, h, PdfiumNative.BGRA, bits, w * 4);
            if (fb == IntPtr.Zero) { DeleteObject(hbmp); return IntPtr.Zero; }
            try
            {
                PdfiumNative.FPDFBitmap_FillRect(fb, 0, 0, w, h, 0xFFFFFFFF); // white paper
                PdfiumNative.FPDF_RenderPageBitmap(fb, page, 0, 0, w, h, 0, PdfiumNative.ANNOT);
            }
            finally
            {
                PdfiumNative.FPDFBitmap_Destroy(fb);
            }
            return hbmp;
        }

        /// <summary>Explorer's thumbnail process starts in System32, so load pdfium.dll from next to this DLL by full path.</summary>
        static void EnsurePdfium()
        {
            if (ready) return;
            string dir = Path.GetDirectoryName(typeof(CoverRenderer).Assembly.Location);
            if (LoadLibraryW(Path.Combine(dir, "pdfium.dll")) == IntPtr.Zero)
                throw new COMException("pdfium.dll not found next to PDFPowerThumbs.dll.", Marshal.GetHRForLastWin32Error());
            PdfiumNative.FPDF_InitLibrary();
            ready = true;
        }

        /// <summary>Feeds PDFium blocks of the stream Explorer gave us, so only the parts needed for page 1 are read.</summary>
        sealed class StreamReader : IDisposable
        {
            readonly IStream stream;
            byte[] blockBuffer = new byte[65536];
            IntPtr bytesRead = Marshal.AllocCoTaskMem(4);

            public StreamReader(IStream s) { stream = s; }

            public int GetBlock(IntPtr param, uint position, IntPtr buf, uint size)
            {
                if (blockBuffer.Length < size) blockBuffer = new byte[size];
                if (!ReadExact(position, blockBuffer, (int)size)) return 0;
                Marshal.Copy(blockBuffer, 0, buf, (int)size);
                return 1;
            }

            /// <summary>Reads exactly count bytes at offset into dest[0..count).</summary>
            public bool ReadExact(long offset, byte[] dest, int count)
            {
                try
                {
                    stream.Seek(offset, 0 /* STREAM_SEEK_SET */, IntPtr.Zero);
                    int done = 0;
                    while (done < count)
                    {
                        int want = count - done;
                        byte[] target = done == 0 ? dest : new byte[want];
                        stream.Read(target, want, bytesRead);
                        int n = Marshal.ReadInt32(bytesRead);
                        if (n <= 0) return false;
                        if (done > 0) System.Buffer.BlockCopy(target, 0, dest, done, n);
                        done += n;
                    }
                    return true;
                }
                catch
                {
                    return false;
                }
            }

            public void Dispose()
            {
                if (bytesRead != IntPtr.Zero) { Marshal.FreeCoTaskMem(bytesRead); bytesRead = IntPtr.Zero; }
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER
        {
            public int biSize, biWidth, biHeight;
            public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        }

        [DllImport("gdi32.dll", SetLastError = true)]
        static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);

        [DllImport("gdi32.dll")]
        static extern bool DeleteObject(IntPtr obj);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr LoadLibraryW(string path);
    }
}

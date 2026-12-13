using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace PdfPower
{
    /// <summary>
    /// PDFium, the PDF engine inside Chrome (third_party/pdfium, shipped as pdfium.dll next to the exe).
    /// Renders straight into our bitmaps' memory. PDFium is not thread-safe, so every call holds one global lock.
    /// </summary>
    sealed class PdfiumEngine : IPdfEngine
    {
        const long InMemoryLimit = 256L * 1024 * 1024;
        const int PageCacheSize = 3;   // loaded pages keep their decoded images, so tiles of one page render fast

        static readonly object Lock = new object();
        static bool initTried, initOk;

        IntPtr doc;
        IntPtr data;                       // the file's bytes, for in-memory documents
        FileStream stream;                 // the file, for documents too big to hold in memory
        Native.GetBlockFn getBlock;        // kept alive while PDFium may call it
        byte[] blockBuffer;
        readonly List<KeyValuePair<int, IntPtr>> pages = new List<KeyValuePair<int, IntPtr>>(); // most recent last

        public string Name { get { return "PDFium"; } }
        public int PageCount { get; private set; }
        public SizeF[] PageSizes { get; private set; }

        PdfiumEngine() { }

        /// <summary>True if pdfium.dll loads and initializes.</summary>
        public static bool IsAvailable
        {
            get
            {
                lock (Lock)
                {
                    if (!initTried)
                    {
                        initTried = true;
                        try { Native.FPDF_InitLibrary(); initOk = true; }
                        catch (DllNotFoundException) { }
                        catch (BadImageFormatException) { }
                        catch (EntryPointNotFoundException) { }
                    }
                    return initOk;
                }
            }
        }

        public static PdfiumEngine Open(string path, string password)
        {
            var e = new PdfiumEngine();
            byte[] pw = password == null ? null : Encoding.UTF8.GetBytes(password + "\0");
            lock (Lock)
            {
                long length = new FileInfo(path).Length;
                if (length <= InMemoryLimit)
                {
                    // Held in memory so the file isn't locked while it's open.
                    byte[] bytes = File.ReadAllBytes(path);
                    e.data = Marshal.AllocHGlobal(bytes.Length);
                    Marshal.Copy(bytes, 0, e.data, bytes.Length);
                    e.doc = Native.FPDF_LoadMemDocument64(e.data, (UIntPtr)bytes.Length, pw);
                }
                else
                {
                    if (length > uint.MaxValue) throw new PdfOpenException("PDF files over 4 GB are not supported.", 0);
                    e.stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    e.getBlock = e.ReadBlock;
                    var access = new Native.FileAccess
                    {
                        FileLen = (uint)length,
                        GetBlock = Marshal.GetFunctionPointerForDelegate(e.getBlock),
                        Param = IntPtr.Zero
                    };
                    e.doc = Native.FPDF_LoadCustomDocument(ref access, pw);
                }

                if (e.doc == IntPtr.Zero)
                {
                    uint err = Native.FPDF_GetLastError();
                    e.Dispose();
                    throw OpenError(err);
                }

                e.PageCount = Math.Max(0, Native.FPDF_GetPageCount(e.doc));
                e.PageSizes = new SizeF[e.PageCount];
                for (int i = 0; i < e.PageCount; i++)
                {
                    Native.SizeF s;
                    if (Native.FPDF_GetPageSizeByIndexF(e.doc, i, out s) == 0) { s.Width = 612; s.Height = 792; }
                    // points (1/72 in) to DIPs (1/96 in)
                    e.PageSizes[i] = new SizeF(Math.Max(1, s.Width * 96f / 72f), Math.Max(1, s.Height * 96f / 72f));
                }
            }
            return e;
        }

        static Exception OpenError(uint err)
        {
            switch (err)
            {
                case 2: return new PdfOpenException("The file could not be opened.", 0);
                case 3: return new PdfOpenException("The file is not a PDF, or it is damaged.", 0);
                case 4: return new PdfOpenException("This PDF needs a password.", PdfDoc.WrongPasswordHResult);
                case 5: return new PdfOpenException("This PDF uses an unsupported security scheme.", 0);
                default: return new PdfOpenException("PDFium could not open the file (error " + err + ").", 0);
            }
        }

        int ReadBlock(IntPtr param, uint position, IntPtr buf, uint size)
        {
            try
            {
                if (blockBuffer == null || blockBuffer.Length < size) blockBuffer = new byte[Math.Max(size, 65536)];
                stream.Position = position;
                int done = 0;
                while (done < size)
                {
                    int n = stream.Read(blockBuffer, done, (int)size - done);
                    if (n <= 0) return 0;
                    done += n;
                }
                Marshal.Copy(blockBuffer, 0, buf, (int)size);
                return 1;
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>A loaded page handle, from a small cache. Call with Lock held.</summary>
        IntPtr GetPage(int index)
        {
            for (int i = 0; i < pages.Count; i++)
            {
                if (pages[i].Key != index) continue;
                var hit = pages[i];
                pages.RemoveAt(i);
                pages.Add(hit);
                return hit.Value;
            }
            IntPtr p = Native.FPDF_LoadPage(doc, index);
            if (p == IntPtr.Zero) return IntPtr.Zero;
            pages.Add(new KeyValuePair<int, IntPtr>(index, p));
            if (pages.Count > PageCacheSize)
            {
                Native.FPDF_ClosePage(pages[0].Value);
                pages.RemoveAt(0);
            }
            return p;
        }

        public Bitmap RenderRegion(int index, RectangleF src, int pxW, int pxH, bool forPrint)
        {
            pxW = Math.Max(1, pxW);
            pxH = Math.Max(1, pxH);
            lock (Lock)
            {
                if (doc == IntPtr.Zero) return null;
                IntPtr page = GetPage(index);
                if (page == IntPtr.Zero) return null;

                SizeF ps = PageSizes[index];
                if (src.IsEmpty) src = new RectangleF(0, 0, ps.Width, ps.Height);
                // PDFium first maps the page to a points-sized, top-left-origin box (rotation applied);
                // this matrix then scales points to pixels and shifts the wanted area to the bitmap's origin.
                double sx = pxW / (double)src.Width, sy = pxH / (double)src.Height;   // pixels per DIP
                var m = new Native.Matrix
                {
                    A = (float)(sx * 96 / 72), B = 0, C = 0, D = (float)(sy * 96 / 72),
                    E = (float)(-src.X * sx), F = (float)(-src.Y * sy)
                };
                var clip = new Native.RectF { Left = 0, Top = 0, Right = pxW, Bottom = pxH };

                var bmp = new Bitmap(pxW, pxH, PixelFormat.Format32bppPArgb);
                BitmapData bits = bmp.LockBits(new Rectangle(0, 0, pxW, pxH), ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
                try
                {
                    IntPtr fb = Native.FPDFBitmap_CreateEx(pxW, pxH, Native.BGRA, bits.Scan0, bits.Stride);
                    if (fb == IntPtr.Zero) throw new OutOfMemoryException("PDFium could not create a bitmap.");
                    try
                    {
                        Native.FPDFBitmap_FillRect(fb, 0, 0, pxW, pxH, 0xFFFFFFFF); // opaque white paper
                        Native.FPDF_RenderPageBitmapWithMatrix(fb, page, ref m, ref clip,
                            Native.ANNOT | (forPrint ? Native.PRINTING : 0));
                    }
                    finally
                    {
                        Native.FPDFBitmap_Destroy(fb); // our buffer stays ours
                    }
                }
                finally
                {
                    bmp.UnlockBits(bits);
                }
                return bmp;
            }
        }

        public void Dispose()
        {
            lock (Lock)
            {
                foreach (var kv in pages) Native.FPDF_ClosePage(kv.Value);
                pages.Clear();
                if (doc != IntPtr.Zero) { Native.FPDF_CloseDocument(doc); doc = IntPtr.Zero; }
                if (data != IntPtr.Zero) { Marshal.FreeHGlobal(data); data = IntPtr.Zero; }
                if (stream != null) { stream.Dispose(); stream = null; }
            }
        }

        static class Native
        {
            const string Dll = "pdfium.dll";
            public const int BGRA = 4;
            public const int ANNOT = 0x01;
            public const int PRINTING = 0x800;

            [StructLayout(LayoutKind.Sequential)]
            public struct SizeF { public float Width, Height; }

            [StructLayout(LayoutKind.Sequential)]
            public struct Matrix { public float A, B, C, D, E, F; }

            [StructLayout(LayoutKind.Sequential)]
            public struct RectF { public float Left, Top, Right, Bottom; }

            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            public delegate int GetBlockFn(IntPtr param, uint position, IntPtr buf, uint size);

            [StructLayout(LayoutKind.Sequential)]
            public struct FileAccess
            {
                public uint FileLen;      // C "unsigned long": 32 bits on Windows
                public IntPtr GetBlock;
                public IntPtr Param;
            }

            [DllImport(Dll)] public static extern void FPDF_InitLibrary();
            [DllImport(Dll)] public static extern IntPtr FPDF_LoadMemDocument64(IntPtr data, UIntPtr size, byte[] password);
            [DllImport(Dll)] public static extern IntPtr FPDF_LoadCustomDocument(ref FileAccess access, byte[] password);
            [DllImport(Dll)] public static extern uint FPDF_GetLastError();
            [DllImport(Dll)] public static extern int FPDF_GetPageCount(IntPtr doc);
            [DllImport(Dll)] public static extern int FPDF_GetPageSizeByIndexF(IntPtr doc, int index, out SizeF size);
            [DllImport(Dll)] public static extern IntPtr FPDF_LoadPage(IntPtr doc, int index);
            [DllImport(Dll)] public static extern void FPDF_ClosePage(IntPtr page);
            [DllImport(Dll)] public static extern void FPDF_CloseDocument(IntPtr doc);
            [DllImport(Dll)] public static extern IntPtr FPDFBitmap_CreateEx(int width, int height, int format, IntPtr firstScan, int stride);
            [DllImport(Dll)] public static extern int FPDFBitmap_FillRect(IntPtr bitmap, int left, int top, int width, int height, uint color);
            [DllImport(Dll)] public static extern void FPDFBitmap_Destroy(IntPtr bitmap);
            [DllImport(Dll)] public static extern void FPDF_RenderPageBitmapWithMatrix(IntPtr bitmap, IntPtr page, ref Matrix matrix, ref RectF clipping, int flags);
        }
    }
}

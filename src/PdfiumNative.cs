using System;
using System.Runtime.InteropServices;

namespace PdfPower
{
    /// <summary>P/Invoke declarations for pdfium.dll, shared by the app and the Explorer thumbnail handler.</summary>
    static class PdfiumNative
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
        [DllImport(Dll)] public static extern void FPDF_RenderPageBitmap(IntPtr bitmap, IntPtr page, int startX, int startY, int sizeX, int sizeY, int rotate, int flags);
        [DllImport(Dll)] public static extern void FPDF_RenderPageBitmapWithMatrix(IntPtr bitmap, IntPtr page, ref Matrix matrix, ref RectF clipping, int flags);
    }
}

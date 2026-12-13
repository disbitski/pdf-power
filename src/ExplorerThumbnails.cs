using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace PdfPower
{
    /// <summary>
    /// Fills File Explorer's thumbnail cache for PDFs. The cover itself is drawn by PDF Power's thumbnail handler
    /// (PDFPowerThumbs.dll, registered by the installer); asking the cache for a thumbnail makes Windows run it
    /// and keep the result, so folders show covers right away. Nothing is written into the PDF files.
    /// </summary>
    static class ExplorerThumbnails
    {
        // Explorer's thumbnail cache buckets: 256 covers Large icons at 250% scaling, 1024 Extra large.
        static readonly uint[] Sizes = { 256, 1024 };
        const uint WTS_EXTRACT = 0; // use the cached cover if it's current, otherwise build and cache one

        /// <summary>True when the installer has registered PDF Power's thumbnail handler.</summary>
        public static bool HandlerInstalled
        {
            get
            {
                using (var k = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(@"CLSID\{8E8824D5-31F8-4E62-906D-F885D40F8DA6}\InprocServer32"))
                    return k != null;
            }
        }

        /// <summary>Makes sure Explorer has a cover thumbnail for one PDF. Returns false if none could be made.</summary>
        public static bool Ensure(string path)
        {
            IThumbnailCache cache = null;
            IShellItem item = null;
            try
            {
                cache = (IThumbnailCache)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("50EF4544-AC9F-4A8E-B21B-8A26180DB13F")));
                Guid iid = typeof(IShellItem).GUID;
                if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out item) < 0 || item == null) return false;
                foreach (uint size in Sizes)
                {
                    IntPtr bmp;
                    uint flags;
                    int hr = cache.GetThumbnail(item, size, WTS_EXTRACT, out bmp, out flags, IntPtr.Zero);
                    if (bmp != IntPtr.Zero) Marshal.Release(bmp);
                    if (hr < 0) return false;
                }
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (item != null) Marshal.ReleaseComObject(item);
                if (cache != null) Marshal.ReleaseComObject(cache);
            }
        }

        /// <summary>Runs work on a low-priority background STA thread (shell COM needs one), ignoring failures.</summary>
        public static void RunInBackground(Action work)
        {
            var t = new Thread(() => { try { work(); } catch { } });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Priority = ThreadPriority.BelowNormal;
            t.Start();
        }

        /// <summary>All PDFs in a folder and its subfolders, skipping folders that can't be read.</summary>
        public static List<string> PdfsIn(string folder)
        {
            var result = new List<string>();
            var pending = new Stack<string>();
            pending.Push(folder);
            while (pending.Count > 0)
            {
                string dir = pending.Pop();
                try
                {
                    foreach (string f in Directory.GetFiles(dir, "*.pdf")) result.Add(f);
                    foreach (string d in Directory.GetDirectories(dir))
                    {
                        if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) == 0) pending.Push(d);
                    }
                }
                catch (UnauthorizedAccessException) { }
                catch (IOException) { }
            }
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem { }

        [ComImport, Guid("F676C15D-596A-4ce2-8234-33996F445DB1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IThumbnailCache
        {
            [PreserveSig]
            int GetThumbnail(IShellItem item, uint size, uint flags, out IntPtr sharedBitmap, out uint cacheFlags, IntPtr thumbnailId);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHCreateItemFromParsingName(string path, IntPtr bindCtx, ref Guid riid, out IShellItem item);
    }

    /// <summary>The modern Windows folder picker (IFileOpenDialog in folder mode).</summary>
    static class FolderPicker
    {
        public static string Pick(IntPtr owner, string title, string startFolder)
        {
            var dlg = (IFileOpenDialog)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")));
            try
            {
                uint opts;
                dlg.GetOptions(out opts);
                dlg.SetOptions(opts | 0x20 /* FOS_PICKFOLDERS */ | 0x40 /* FOS_FORCEFILESYSTEM */);
                dlg.SetTitle(title);
                if (!string.IsNullOrEmpty(startFolder) && Directory.Exists(startFolder))
                {
                    Guid iid = typeof(IShellItem).GUID;
                    IShellItem start;
                    if (SHCreateItemFromParsingName(startFolder, IntPtr.Zero, ref iid, out start) >= 0) dlg.SetFolder(start);
                }
                if (dlg.Show(owner) < 0) return null; // cancelled
                IShellItem result;
                dlg.GetResult(out result);
                IntPtr p;
                result.GetDisplayName(0x80058000 /* SIGDN_FILESYSPATH */, out p);
                try { return Marshal.PtrToStringUni(p); }
                finally { Marshal.FreeCoTaskMem(p); }
            }
            catch (COMException)
            {
                return null;
            }
            finally
            {
                Marshal.ReleaseComObject(dlg);
            }
        }

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem parent);
            void GetDisplayName(uint sigdn, out IntPtr name);
        }

        // IFileOpenDialog : IFileDialog : IModalWindow. Only the methods up to GetResult are declared, in vtable order.
        [ComImport, Guid("d57c7288-d4ad-4768-be02-9d969532d960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOpenDialog
        {
            [PreserveSig] int Show(IntPtr owner);
            void SetFileTypes(uint count, IntPtr specs);
            void SetFileTypeIndex(uint index);
            void GetFileTypeIndex(out uint index);
            void Advise(IntPtr events, out uint cookie);
            void Unadvise(uint cookie);
            void SetOptions(uint options);
            void GetOptions(out uint options);
            void SetDefaultFolder(IShellItem item);
            void SetFolder(IShellItem item);
            void GetFolder(out IShellItem item);
            void GetCurrentSelection(out IShellItem item);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetFileName(out IntPtr name);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void GetResult(out IShellItem item);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHCreateItemFromParsingName(string path, IntPtr bindCtx, ref Guid riid, out IShellItem item);
    }
}

using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace PdfPower
{
    /// <summary>
    /// Passwords of PDFs you've unlocked, so their covers can show in File Explorer and they open without asking.
    /// Each is encrypted with Windows DPAPI for the current user (only your Windows account can decrypt it) and
    /// stored under HKCU\Software\PDF Power\Passwords. Explorer gives the thumbnail handler the file's contents but
    /// not its name, so entries are keyed by a fingerprint of the contents: SHA-256 of the length plus the first
    /// and last 64 KB (the end holds the PDF's trailer and ID). Shared by the app and PDFPowerThumbs.dll.
    /// </summary>
    static class PasswordStore
    {
        const string KeyPath = @"Software\PDF Power\Passwords";
        const int Chunk = 64 * 1024;
        static readonly byte[] Entropy = Encoding.UTF8.GetBytes("PDF Power saved PDF password v1");

        /// <summary>Reads exactly count bytes at offset into buffer[0..count). Returns false on a short read.</summary>
        public delegate bool ReadExact(long offset, byte[] buffer, int count);

        public static string Fingerprint(long length, ReadExact read)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] len = BitConverter.GetBytes(length);
                sha.TransformBlock(len, 0, len.Length, null, 0);

                int headN = (int)Math.Min(Chunk, length);
                var head = new byte[headN];
                if (!read(0, head, headN)) throw new IOException("Short read.");
                sha.TransformBlock(head, 0, headN, null, 0);

                long tailStart = Math.Max(headN, length - Chunk);
                int tailN = (int)(length - tailStart);
                var tail = new byte[tailN];
                if (tailN > 0 && !read(tailStart, tail, tailN)) throw new IOException("Short read.");
                sha.TransformFinalBlock(tail, 0, tailN);

                var sb = new StringBuilder(64);
                foreach (byte b in sha.Hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        public static string FingerprintOfFile(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                return Fingerprint(fs.Length, (offset, buffer, count) =>
                {
                    fs.Position = offset;
                    int done = 0;
                    while (done < count)
                    {
                        int n = fs.Read(buffer, done, count - done);
                        if (n <= 0) return false;
                        done += n;
                    }
                    return true;
                });
            }
        }

        public static string Lookup(string fingerprint)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(KeyPath))
                {
                    var data = k == null ? null : k.GetValue(fingerprint) as byte[];
                    if (data == null) return null;
                    return Encoding.UTF8.GetString(ProtectedData.Unprotect(data, Entropy, DataProtectionScope.CurrentUser));
                }
            }
            catch
            {
                return null;
            }
        }

        public static string LookupFile(string path)
        {
            try { return Lookup(FingerprintOfFile(path)); }
            catch { return null; }
        }

        public static void SaveForFile(string path, string password)
        {
            try
            {
                byte[] data = ProtectedData.Protect(Encoding.UTF8.GetBytes(password), Entropy, DataProtectionScope.CurrentUser);
                string fp = FingerprintOfFile(path);
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(KeyPath))
                    k.SetValue(fp, data, RegistryValueKind.Binary);
            }
            catch
            {
                // Not being able to remember a password only means it's asked for again.
            }
        }

        public static int Count
        {
            get
            {
                try
                {
                    using (RegistryKey k = Registry.CurrentUser.OpenSubKey(KeyPath))
                        return k == null ? 0 : k.ValueCount;
                }
                catch
                {
                    return 0;
                }
            }
        }

        public static void ForgetAll()
        {
            Registry.CurrentUser.DeleteSubKeyTree(KeyPath, false);
        }
    }
}

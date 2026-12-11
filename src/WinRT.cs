using System;
using System.Threading.Tasks;
using Windows.Foundation;

namespace PdfPower
{
    /// <summary>
    /// Minimal bridge from WinRT async operations to .NET tasks. Written by hand so the
    /// app builds with the C# compiler that ships with Windows (no SDK needed).
    /// </summary>
    static class WinRT
    {
        public static Task<T> AsTask<T>(IAsyncOperation<T> op)
        {
            var tcs = new TaskCompletionSource<T>();
            op.Completed = (o, status) =>
            {
                if (status == AsyncStatus.Completed) tcs.TrySetResult(o.GetResults());
                else if (status == AsyncStatus.Error) tcs.TrySetException(o.ErrorCode);
                else tcs.TrySetCanceled();
            };
            return tcs.Task;
        }

        public static Task AsTask(IAsyncAction op)
        {
            var tcs = new TaskCompletionSource<bool>();
            op.Completed = (o, status) =>
            {
                if (status == AsyncStatus.Completed) tcs.TrySetResult(true);
                else if (status == AsyncStatus.Error) tcs.TrySetException(o.ErrorCode);
                else tcs.TrySetCanceled();
            };
            return tcs.Task;
        }

        /// <summary>Blocks until done. Only call off the UI thread. Rethrows the original exception.</summary>
        public static T Wait<T>(IAsyncOperation<T> op)
        {
            return AsTask(op).GetAwaiter().GetResult();
        }

        public static void Wait(IAsyncAction op)
        {
            AsTask(op).GetAwaiter().GetResult();
        }
    }
}

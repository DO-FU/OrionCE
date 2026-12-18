using System;
using System.Threading;
using System.Windows.Threading;
using OrionCE.Bridge;

namespace OrionCE.Core
{
    public sealed class CoreLoop : IDisposable
    {
        private volatile bool isRun;
        private Thread? watchTh;
        private ManualResetEvent? stopEvt;

        public void Start(Dispatcher disp)
        {
            if (watchTh != null) return;

            IntPtr wakePtr = NativeApi.GetWakeupEventHandle();
            stopEvt = new ManualResetEvent(false);
            IntPtr[] handles = wakePtr != IntPtr.Zero
                ? new[] { wakePtr, stopEvt.SafeWaitHandle.DangerousGetHandle() }
                : new[] { stopEvt.SafeWaitHandle.DangerousGetHandle() };
            uint count = (uint)handles.Length;

            isRun = true;
            watchTh = new Thread(() =>
            {
                // WAIT ON CORE WAKEUP HANDLE AND DISPATCH NON-BLOCKING TICKS
                while (isRun)
                {
                    _ = Win32Api.WaitForMultipleObjects(count, handles, false, 80);
                    if (!isRun) break;
                    var tick = disp.InvokeAsync(() =>
                    {
                        if (!isRun) return;
                        if (!NativeApi.TickOrionCore())
                            isRun = false;
                    }, DispatcherPriority.Normal);
                    // KEEP AT MOST ONE PENDING DISPATCHER TICK.
                    if (!tick.Task.IsCompleted)
                        _ = WaitHandle.WaitAny(new[] { ((IAsyncResult)tick.Task).AsyncWaitHandle, stopEvt });
                }
            })
            {
                IsBackground = true,
                Name = "OrionCoreWatcher"
            };
            watchTh.Start();
        }

        public void Stop()
        {
            // SIGNAL WATCHER EXIT AND JOIN CLEANLY BEFORE CORE SHUTDOWN
            isRun = false;
            _ = stopEvt?.Set();
            watchTh?.Join();
            watchTh = null;
            stopEvt?.Dispose();
            stopEvt = null;
        }

        public void Dispose()
        {
            Stop();
        }
    }
}

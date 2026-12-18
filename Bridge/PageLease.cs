using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace OrionCE.Bridge;

internal sealed class PageLease : IDisposable
{
    private const string Lib = "WebKit2.dll";
    private const string World = "orionce.idle";
    private readonly nint page;
    internal PageLease(nint hwnd) => page = OrionCERetainPage(hwnd);
    internal bool Restore(Session state)
    {
        if (page == 0) return false;
        state.Restore(page);
        return true;
    }
    internal int Pid => page == 0 ? 0 : WKPageGetProcessIdentifier(page);
    public void Dispose() { if (page != 0) WKRelease(page); }

    internal sealed class Session(nint state) : IDisposable
    {
        private nint handle = state;
        internal void Restore(nint target) => WKPageRestoreFromSessionState(target, handle);
        public void Dispose()
        {
            if (handle != 0) WKRelease(handle);
            handle = 0;
        }
    }

    private const string Check = """
        if (globalThis.clean !== true || document.readyState !== 'complete' ||
            document.designMode === 'on' ||
            document.querySelector('audio,video,iframe,frame,object,embed,[contenteditable],[role="textbox"]'))
            return false;
        for (const node of document.querySelectorAll('input,textarea,select')) {
            if (node.type === 'hidden') continue;
            if (node.type === 'checkbox' || node.type === 'radio') {
                const initial = globalThis.initialChecks.get(node) ?? node.defaultChecked;
                if (node.checked !== initial) return false;
            } else if (node instanceof HTMLSelectElement) {
                if ([...node.options].some(o => o.selected !== o.defaultSelected)) return false;
            } else if (node.value !== node.defaultValue)
                return false;
        }
        return true;
        """;

    private bool Quiet => page != 0 && WKPageGetMediaState(page) == 0 &&
        WKPageIsPlayingAudio(page) == 0 && WKPageGetEstimatedProgress(page) >= 1;

    private delegate void Reply(nint result, nint error, nint data);
    private static readonly Reply OnReply = (result, error, data) =>
    {
        var handle = GCHandle.FromIntPtr(data);
        var task = (TaskCompletionSource<bool>)handle.Target!;
        handle.Free();
        task.TrySetResult(error == 0 && result != 0 &&
            WKGetTypeID(result) == WKBooleanGetTypeID() && WKBooleanGetValue(result) != 0);
    };

    internal async Task<bool> CanSleepAsync()
    {
        if (!Quiet) return false;
        var task = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var script = WKStringCreateWithUTF8CString(Check);
        var world = WKStringCreateWithUTF8CString(World);
        var data = GCHandle.ToIntPtr(GCHandle.Alloc(task));
        // NEBULA REQUIRES AN ARGUMENT MAP EVEN FOR A PARAMETERLESS FUNCTION.
        var args = WKMutableDictionaryCreate();
        WKPageCallAsyncJavaScriptInWorld(page, script, args, world, data, OnReply);
        WKRelease(args);
        WKRelease(world);
        WKRelease(script);
        return await task.Task;
    }

    internal Session? SaveSession()
    {
        if (!Quiet) return null;
        var state = WKPageCopySessionState(page, 0, 0);
        return state == 0 ? null : new Session(state);
    }


    [DllImport("OrionEngineWK.dll")] private static extern nint OrionCERetainPage(nint hwnd);
    [DllImport(Lib)] private static extern int WKPageGetProcessIdentifier(nint page);
    [DllImport(Lib)] private static extern void WKRelease(nint value);
    [DllImport(Lib)] private static extern nint WKStringCreateWithUTF8CString([MarshalAs(UnmanagedType.LPUTF8Str)] string text);
    [DllImport(Lib)] private static extern nint WKMutableDictionaryCreate();
    [DllImport(Lib)] private static extern void WKPageCallAsyncJavaScriptInWorld(nint page, nint script, nint args, nint world, nint data, Reply callback);
    [DllImport(Lib)] private static extern uint WKPageGetMediaState(nint page);
    [DllImport(Lib)] private static extern byte WKPageIsPlayingAudio(nint page);
    [DllImport(Lib)] private static extern double WKPageGetEstimatedProgress(nint page);
    [DllImport(Lib)] private static extern nuint WKGetTypeID(nint value);
    [DllImport(Lib)] private static extern nuint WKBooleanGetTypeID();
    [DllImport(Lib)] private static extern byte WKBooleanGetValue(nint value);
    [DllImport(Lib)] private static extern nint WKPageCopySessionState(nint page, nint data, nint filter);
    [DllImport(Lib)] private static extern void WKPageRestoreFromSessionState(nint page, nint state);
}

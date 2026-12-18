using System;
using System.Net;
using OrionCE.Core;

namespace OrionCE.Bridge
{
    public sealed class WebViewHost : IDisposable
    {
        private readonly EventBus evtBus;
        private readonly long tabId;
        private readonly NativeApi.BrowserCallbacks cbData;
        private bool isDisp;

        public IntPtr Hwnd { get; private set; }
        public bool IsLoading { get; private set; }

        public WebViewHost(long id, IntPtr parentHwnd, long profileId, EventBus bus, string? url = null)
        {
            tabId = id;
            evtBus = bus;
            cbData = BuildCallbacks();

            // CREATE NATIVE WEBKIT WINDOW AND CONFIGURE EXTENSION RUNTIME
            Hwnd = string.IsNullOrEmpty(url)
                ? NativeApi.CreateOrionWindow(parentHwnd, cbData, profileId)
                : NativeApi.CreateOrionWindowWithUrl(parentHwnd, cbData, profileId, url);

            if (Hwnd == IntPtr.Zero)
                throw new InvalidOperationException("FAILED TO CREATE WEBKIT VIEW HWND.");

            NativeApi.ConfigureWebViewExtensions(Hwnd, profileId);
#if MEDIA_QA
            if (!Uri.TryCreate(url, UriKind.Absolute, out var probeUrl) || probeUrl.Scheme != "https" ||
                probeUrl.Host is not ("www.youtube.com" or "www.dailymotion.com" or "dai.ly" or "geo.dailymotion.com" or "ok.ru" or "rumble.com")) return;
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            timer.Tick += (_, _) => {
                timer.Stop();
                if (isDisp) return;
                using var stream = typeof(WebViewHost).Assembly.GetManifestResourceStream("MediaQA.js");
                if (stream == null) return;
                using var reader = new System.IO.StreamReader(stream);
                NativeApi.InjectScript(Hwnd, reader.ReadToEnd());
            };
            timer.Start();
#endif
        }

        public void AttachPopup(IntPtr hwnd)
        {
            Hwnd = hwnd;
        }

        public void CaptureSnapshot(int maxW = 260)
        {
            if (!isDisp && Hwnd != IntPtr.Zero)
                NativeApi.RequestTabSnapshot(Hwnd, maxW);
        }

        private WebViewHost(long id, EventBus bus)
        {
            tabId = id;
            evtBus = bus;
            cbData = BuildCallbacks();
        }

        public static (WebViewHost Host, NativeApi.BrowserCallbacks Callbacks) CreateDetached(long id, EventBus bus)
        {
            var host = new WebViewHost(id, bus);
            return (host, host.cbData);
        }

        private NativeApi.BrowserCallbacks BuildCallbacks()
        {
            // ROUTE ALL NATIVE CALLBACKS NON-BLOCKINGLY INTO EVENT BUS
            return new NativeApi.BrowserCallbacks
            {
                ProgressChanged = p => evtBus.Post(new UiEvt(UiEvtKind.Progress, tabId, Num: p)),
                LoadingStateChanged = v =>
                {
                    bool load = v != 0;
                    IsLoading = load;
                    Program.Log($"WK LOAD {tabId}: {load}");
                    evtBus.Post(new UiEvt(UiEvtKind.Loading, tabId, Flag: load));
                },
                ActiveURLChanged = u =>
                {
                    evtBus.Post(new UiEvt(UiEvtKind.Url, tabId, Text: u ?? string.Empty));
                },
                TitleChanged = t =>
                {
#if MEDIA_QA
                    Program.Log($"WK TITLE {tabId}: {t}");
#endif
                    evtBus.Post(new UiEvt(UiEvtKind.Title, tabId, Text: t ?? string.Empty));
                },
                FaviconUrlChanged = (pg, ic) => evtBus.Post(new UiEvt(UiEvtKind.Favicon, tabId, Text: pg ?? string.Empty, Extra: ic ?? string.Empty)),
                NavigationStateChanged = (b, f) => evtBus.Post(new UiEvt(UiEvtKind.NavState, tabId, Flag: b != 0, Flag2: f != 0)),
                ElementFullscreenChanged = f => evtBus.Post(new UiEvt(UiEvtKind.Fullscreen, tabId, Flag: f != 0)),
                SnapshotTaken = (ptr, len) =>
                {
                    if (ptr == IntPtr.Zero || len <= 0 || len > 4_000_000) return;
                    var buf = new byte[len];
                    System.Runtime.InteropServices.Marshal.Copy(ptr, buf, 0, len);
                    evtBus.Post(new UiEvt(UiEvtKind.Snapshot, tabId, Data: buf));
                },
                FormSubmit = j => evtBus.Post(new UiEvt(UiEvtKind.FormSubmit, tabId, Text: j ?? string.Empty)),
                WebProcessTerminated = (p, c, r) =>
                {
                    Services.Diagnostics.Record(Services.Incident.WebProcessExit, nativeCode: unchecked((int)c));
                    evtBus.Post(new UiEvt(UiEvtKind.ProcessExit, tabId, Text: p ?? string.Empty, Extra: r ?? string.Empty));
                },
                CloseRequested = () => evtBus.Post(new UiEvt(UiEvtKind.CloseReq, tabId)),
                NavigationError = (cat, code, failUrl, desc) =>
                {
                    Services.Diagnostics.Record(Services.Incident.NavigationError, nativeCode: code);
                    return BuildErrorHtml(cat, code, failUrl, desc);
                }
            };
        }

        private static string BuildErrorHtml(int cat, int code, string url, string desc)
        {
            // RETURN OPAQUE CLEAN DARK ERROR PAGE ON NAVIGATION FAILURE
            string safeUrl = WebUtility.HtmlEncode(url);
            string safeDesc = WebUtility.HtmlEncode(desc);
            return $@"<!DOCTYPE html>
<html><head><meta charset='utf-8'><title>Error</title>
<style>
body{{background:#121316;color:#ECEEF2;font-family:Roboto,Segoe UI,sans-serif;display:flex;align-items:center;justify-content:center;height:100vh;margin:0;}}
.card{{background:#1F2229;border:1px solid #2C303A;border-radius:12px;padding:28px;max-width:520px;width:90%;}}
h2{{margin:0 0 8px 0;font-size:20px;}}
p{{color:#9AA2B1;font-size:14px;line-height:1.5;word-break:break-word;}}
code{{display:block;margin-top:12px;padding:10px;background:#14161A;border-radius:8px;color:#4C8DFF;font-size:12px;}}
</style></head>
<body><div class='card'>
<h2>No se pudo cargar la página</h2>
<p>{safeDesc}</p>
<code>{safeUrl} (Cat {cat}, Code {code})</code>
</div></body></html>";
        }

        private int navigation;
        public async void LoadUrl(string url)
        {
            int current = ++navigation;
            if (System.Windows.Application.Current is App app && app.ExtSvc.Installed.Count > 0 &&
                Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
            {
                // The initial WKView starts asynchronous filter compilation. Keep the UI responsive.
                var deadline = Environment.TickCount64 + 2500;
                while (!app.FilterSetup.IsCompleted || NativeApi.FiltersCompiling())
                {
                    if (Environment.TickCount64 >= deadline) break;
                    await System.Threading.Tasks.Task.Delay(16);
                    if (isDisp || current != navigation) return;
                }
            }
            if (!isDisp && Hwnd != IntPtr.Zero)
                _ = NativeApi.LoadURL(Hwnd, url);
        }

        public void Reload(bool bypass = false)
        {
            if (isDisp || Hwnd == IntPtr.Zero) return;
            if (bypass) NativeApi.ReloadBypassingCache(Hwnd);
            else NativeApi.Reload(Hwnd);
        }

        public void GoBack()
        {
            if (!isDisp && Hwnd != IntPtr.Zero)
                NativeApi.Backward(Hwnd);
        }

        public void GoForward()
        {
            if (!isDisp && Hwnd != IntPtr.Zero)
                NativeApi.Forward(Hwnd);
        }

        public void OpenDevTools()
        {
            if (!isDisp && Hwnd != IntPtr.Zero)
                NativeApi.ShowDevTools(Hwnd, -1, -1);
        }

        public void Dispose()
        {
            if (isDisp) return;
            isDisp = true;
            if (Hwnd != IntPtr.Zero)
            {
                NativeApi.DestroyOrionWindow(Hwnd);
                Hwnd = IntPtr.Zero;
            }
        }
    }
}

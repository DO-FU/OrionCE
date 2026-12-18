using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.Win32.SafeHandles;
using OrionCE.Bridge;
using OrionCE.Core;
using OrionCE.Models;

namespace OrionCE.Services
{
    public sealed record DownEvt(bool IsDel, long Id, DownItem? Item);

    public sealed class DownSvc : IDisposable
    {
        private readonly Channel<DownEvt> dlChan;
        private readonly CancellationTokenSource cts;
        private readonly ThemeSvc themeSvc;
        private readonly Dispatcher disp;
        private readonly HttpClient http;
        private readonly Dictionary<long, CancellationTokenSource> jobCts = new();
        private readonly string histPath;
        private NativeApi.DlChangedCb? addCb;
        private NativeApi.DlChangedCb? updCb;
        private NativeApi.DlDeletedCb? delCb;
        private long nextAccId = -1;

        public ObservableCollection<DownItem> Items { get; } = new();

        public DownSvc(long profileId, ThemeSvc theme, Dispatcher uiDisp)
        {
            themeSvc = theme;
            disp = uiDisp;
            histPath = Path.Combine(PortableEnv.DataDir, "orionce_downloads.json");
            dlChan = Channel.CreateUnbounded<DownEvt>(new UnboundedChannelOptions
            {
                SingleReader = true,
                SingleWriter = false
            });
            cts = new CancellationTokenSource();

            var handler = new HttpClientHandler
            {
                AutomaticDecompression = System.Net.DecompressionMethods.None,
                AllowAutoRedirect = true
            };
            http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(30) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd(ThemeSvc.DefUa);

            LoadHistory();
            foreach (DlNative raw in NativeApi.ReadDownloads(profileId))
                MergeInitItem(MapNative(raw));

            // ROOT CALLBACK DELEGATES TO PREVENT GARBAGE COLLECTION
            addCb = ptr => PostEntry(ptr);
            updCb = ptr => PostEntry(ptr);
            delCb = id => _ = dlChan.Writer.TryWrite(new DownEvt(true, id, null));
            NativeApi.SetDownloadCallbacks(addCb, updCb, delCb);

            _ = PumpAsync(disp, cts.Token);
        }

        private void MergeInitItem(DownItem item)
        {
            foreach (DownItem e in Items)
            {
                if (e.Id == item.Id && e.Id > 0) return;
            }
            Items.Add(item);
        }

        private void LoadHistory()
        {
            try
            {
                if (!File.Exists(histPath)) return;
                List<DownItem>? saved = JsonSerializer.Deserialize<List<DownItem>>(File.ReadAllText(histPath));
                if (saved == null) return;
                foreach (DownItem item in saved)
                {
                    if (item.Id <= nextAccId) nextAccId = item.Id - 1;
                    if (item.State is 0 or 1) item.State = 5;
                    Items.Add(item);
                }
            }
            catch
            {
                // IGNORE CORRUPT DOWNLOAD HISTORY
            }
        }

        public void SaveHistory()
        {
            try
            {
                var list = new List<DownItem>(Items.Count);
                foreach (DownItem item in Items)
                    if (item.Id < 0) list.Add(item);
                File.WriteAllText(histPath, JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch
            {
                // IGNORE IO ERRORS ON SAVE
            }
        }

        public Task StartAcceleratedAsync(string rawUrl, int threads = 8)
        {
            if (!Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out Uri? uri)
                || (uri.Scheme != "http" && uri.Scheme != "https"))
                return Task.CompletedTask;

            int segs = Math.Clamp(threads, 1, 16);
            string guessName = Path.GetFileName(uri.LocalPath);
            if (string.IsNullOrWhiteSpace(guessName)) guessName = "archivo.bin";

            var item = new DownItem
            {
                Id = nextAccId--,
                Name = guessName,
                Url = uri.AbsoluteUri,
                IsAccel = true,
                Segments = segs,
                State = 1,
                CreatedAt = DateTime.Now
            };
            Items.Insert(0, item);
            return RunAcceleratedAsync(item, uri, segs);
        }

        private async Task RunAcceleratedAsync(DownItem item, Uri uri, int segs)
        {
            var job = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
            jobCts[item.Id] = job;
            long written = 0;

            try
            {
                // PROBE CONTENT-LENGTH AND ACCEPT-RANGES BEFORE SPLITTING SEGMENTS
                using var headReq = new HttpRequestMessage(HttpMethod.Head, uri);
                using HttpResponseMessage headRsp = await http.SendAsync(headReq, HttpCompletionOption.ResponseHeadersRead, job.Token);
                long total = headRsp.Content.Headers.ContentLength ?? -1;
                bool canRange = headRsp.Headers.AcceptRanges.Contains("bytes");

                string? dispName = headRsp.Content.Headers.ContentDisposition?.FileNameStar
                    ?? headRsp.Content.Headers.ContentDisposition?.FileName;
                if (!string.IsNullOrWhiteSpace(dispName))
                    item.Name = SanitizeFileName(dispName.Trim('"'));

                string dlDir = ResolveDlDir();
                string targetPath = AllocateUniquePath(item.Name, dlDir);
                if (themeSvc.Prefs.AskDlPath)
                {
                    string? picked = await PromptSavePathAsync(Path.GetFileName(targetPath), dlDir);
                    if (string.IsNullOrWhiteSpace(picked))
                    {
                        item.State = 3;
                        SaveHistory();
                        return;
                    }
                    targetPath = picked;
                }
                item.FilePath = targetPath;
                item.Name = Path.GetFileName(targetPath);
                item.TotalBytes = Math.Max(0, total);

                Stopwatch sw = Stopwatch.StartNew();
                long lastSnap = 0;
                double lastSec = 0;

                void TrackBytes(int delta)
                {
                    long cur = Interlocked.Add(ref written, delta);
                    double nowSec = sw.Elapsed.TotalSeconds;
                    if (nowSec - lastSec >= 0.35)
                    {
                        double dt = Math.Max(0.05, nowSec - lastSec);
                        double mbps = ((cur - lastSnap) / 1048576.0) / dt;
                        lastSnap = cur;
                        lastSec = nowSec;
                        _ = disp.InvokeAsync(() =>
                        {
                            item.CurrentBytes = cur;
                            item.SpeedText = $"{mbps:0.0} MB/s";
                        }, DispatcherPriority.Background);
                    }
                }

                if (canRange && total >= 2 * 1024 * 1024 && segs > 1)
                {
                    // MULTI-SEGMENT IDM DOWNLOAD VIA DIRECT RANDOMACCESS FILE HANDLE
                    using SafeFileHandle handle = File.OpenHandle(targetPath, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite, FileOptions.Asynchronous, total);
                    long chunkSz = total / segs;
                    var tasks = new List<Task>(segs);
                    for (int i = 0; i < segs; i++)
                    {
                        long start = i * chunkSz;
                        long end = (i == segs - 1) ? total - 1 : ((i + 1) * chunkSz) - 1;
                        tasks.Add(DownloadRangeAsync(handle, uri, start, end, TrackBytes, job.Token));
                    }
                    await Task.WhenAll(tasks);
                }
                else
                {
                    item.Segments = 1;
                    using HttpResponseMessage rsp = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, job.Token);
                    _ = rsp.EnsureSuccessStatusCode();
                    if (total <= 0)
                        item.TotalBytes = rsp.Content.Headers.ContentLength ?? 0;

                    await using Stream src = await rsp.Content.ReadAsStreamAsync(job.Token);
                    await using FileStream dst = new(targetPath, FileMode.Create, FileAccess.Write, FileShare.None, 131072, true);
                    byte[] buf = new byte[131072];
                    int read;
                    while ((read = await src.ReadAsync(buf, job.Token)) > 0)
                    {
                        await dst.WriteAsync(buf.AsMemory(0, read), job.Token);
                        TrackBytes(read);
                    }
                }

                item.CurrentBytes = written;
                item.SpeedText = string.Empty;
                item.State = 2;
                if (themeSvc.Prefs.AutoClearDl)
                    _ = disp.InvokeAsync(() => { _ = Items.Remove(item); SaveHistory(); });
                else
                    SaveHistory();
            }
            catch (OperationCanceledException)
            {
                if (item.State != 5) item.State = 3;
                item.SpeedText = string.Empty;
                SaveHistory();
            }
            catch (Exception ex)
            {
                Program.Log($"IDM DOWNLOAD ERROR: {ex.Message}");
                item.State = 4;
                item.SpeedText = string.Empty;
                SaveHistory();
            }
            finally
            {
                _ = jobCts.Remove(item.Id);
                job.Dispose();
            }
        }

        private async Task DownloadRangeAsync(
            SafeFileHandle handle,
            Uri uri,
            long start,
            long end,
            Action<int> onBytes,
            CancellationToken tok)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, uri);
            req.Headers.Range = new RangeHeaderValue(start, end);
            using HttpResponseMessage rsp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, tok);
            _ = rsp.EnsureSuccessStatusCode();

            await using Stream stm = await rsp.Content.ReadAsStreamAsync(tok);
            byte[] buf = new byte[65536];
            long offset = start;
            int read;
            while ((read = await stm.ReadAsync(buf, tok)) > 0)
            {
                await RandomAccess.WriteAsync(handle, buf.AsMemory(0, read), offset, tok);
                offset += read;
                onBytes(read);
            }
        }

        public void CancelOrPause(DownItem item, bool pause)
        {
            if (item.Id > 0)
            {
                NativeApi.CancelDownload(item.Id);
                item.State = 3;
                return;
            }

            if (jobCts.TryGetValue(item.Id, out CancellationTokenSource? jCts))
            {
                item.State = pause ? 5 : 3;
                jCts.Cancel();
            }
        }

        public void ResumeAccelerated(DownItem item, int threads)
        {
            if (item.Id >= 0 || string.IsNullOrEmpty(item.Url)) return;
            if (!Uri.TryCreate(item.Url, UriKind.Absolute, out Uri? uri)) return;
            item.State = 1;
            _ = RunAcceleratedAsync(item, uri, Math.Clamp(threads, 1, 16));
        }

        public void RemoveItem(DownItem item)
        {
            CancelOrPause(item, false);
            DeleteDbRow(item);
            _ = Items.Remove(item);
            SaveHistory();
        }

        public void DeleteFile(DownItem item)
        {
            CancelOrPause(item, false);
            if (!string.IsNullOrEmpty(item.FilePath) && File.Exists(item.FilePath))
            {
                try { File.Delete(item.FilePath); } catch { }
            }
            DeleteDbRow(item);
            _ = Items.Remove(item);
            SaveHistory();
        }

        public void ClearCompleted()
        {
            var gone = new List<long>();
            for (int i = Items.Count - 1; i >= 0; i--)
            {
                if (!Items[i].IsActive)
                {
                    if (Items[i].Id > 0) gone.Add(Items[i].Id);
                    Items.RemoveAt(i);
                }
            }
            if (gone.Count > 0) NativeApi.DeleteDownloads(gone.ToArray(), gone.Count);
            SaveHistory();
        }

        // NATIVE DOWNLOADS LIVE IN THE PROFILE DB; REMOVE THE ROW SO THEY DO NOT COME BACK.
        private static void DeleteDbRow(DownItem item)
        {
            if (item.Id > 0) NativeApi.DeleteDownloads(new[] { item.Id }, 1);
        }

        public static void OpenFile(DownItem item)
        {
            if (string.IsNullOrEmpty(item.FilePath) || !File.Exists(item.FilePath)) return;
            _ = Process.Start(new ProcessStartInfo(item.FilePath) { UseShellExecute = true });
        }

        private string ResolveDlDir()
        {
            string dir = themeSvc.Prefs.DlDir;
            return !string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir) ? dir : PortableEnv.DownDir;
        }

        private Task<string?> PromptSavePathAsync(string defName, string initDir)
        {
            var tcs = new TaskCompletionSource<string?>();
            _ = disp.InvokeAsync(() =>
            {
                var dlg = new Microsoft.Win32.SaveFileDialog
                {
                    FileName = defName,
                    InitialDirectory = initDir
                };
                tcs.TrySetResult(dlg.ShowDialog() == true ? dlg.FileName : null);
            });
            return tcs.Task;
        }

        public static void OpenContainingFolder(DownItem item)
        {
            if (!string.IsNullOrEmpty(item.FilePath) && File.Exists(item.FilePath))
                _ = Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{item.FilePath}\"") { UseShellExecute = true });
            else
                _ = Process.Start(new ProcessStartInfo(PortableEnv.DownDir) { UseShellExecute = true });
        }

        private static string AllocateUniquePath(string fileName, string baseDir)
        {
            string clean = SanitizeFileName(fileName);
            string baseName = Path.GetFileNameWithoutExtension(clean);
            string ext = Path.GetExtension(clean);
            Directory.CreateDirectory(baseDir);
            string candidate = Path.Combine(baseDir, clean);
            int idx = 1;
            while (File.Exists(candidate))
                candidate = Path.Combine(baseDir, $"{baseName} ({idx++}){ext}");
            return candidate;
        }

        private static string SanitizeFileName(string raw)
        {
            char[] bad = Path.GetInvalidFileNameChars();
            string clean = Path.GetFileName(raw);
            foreach (char c in bad) clean = clean.Replace(c, '_');
            return string.IsNullOrWhiteSpace(clean) ? "descarga.bin" : clean;
        }

        private void PostEntry(IntPtr ptr)
        {
            if (ptr == IntPtr.Zero) return;
            DlNative raw = Marshal.PtrToStructure<DlNative>(ptr);
            _ = dlChan.Writer.TryWrite(new DownEvt(false, raw.Id, MapNative(raw)));
        }

        private async Task PumpAsync(Dispatcher uiDisp, CancellationToken tok)
        {
            try
            {
                await foreach (DownEvt evt in dlChan.Reader.ReadAllAsync(tok))
                {
                    DownEvt cur = evt;
                    _ = uiDisp.InvokeAsync(() => ApplyEvt(cur), DispatcherPriority.Background);
                }
            }
            catch (OperationCanceledException)
            {
                // EXPECTED ON SHUTDOWN
            }
        }

        private void ApplyEvt(DownEvt evt)
        {
            if (evt.IsDel)
            {
                for (int i = Items.Count - 1; i >= 0; i--)
                {
                    if (Items[i].Id == evt.Id) Items.RemoveAt(i);
                }
                return;
            }

            if (evt.Item == null) return;
            foreach (DownItem existing in Items)
            {
                if (existing.Id == evt.Id)
                {
                    if (evt.Item.State == 2 && themeSvc.Prefs.AutoClearDl)
                    {
                        _ = Items.Remove(existing);
                        return;
                    }
                    existing.CurrentBytes = evt.Item.CurrentBytes;
                    existing.TotalBytes = evt.Item.TotalBytes;
                    existing.State = evt.Item.State;
                    existing.FilePath = evt.Item.FilePath;
                    if (!string.IsNullOrWhiteSpace(evt.Item.Name)) existing.Name = evt.Item.Name;
                    return;
                }
            }
            if (evt.Item.State == 2 && themeSvc.Prefs.AutoClearDl) return;
            Items.Insert(0, evt.Item);
        }

        // MAP NATIVE DB STATES (DOWNLOADING/FINISHED/PAUSED/FAILED/CANCELLED/CANCELLING) TO UI STATES.
        private static int MapState(int native) => native switch
        {
            0 => 1,
            1 => 2,
            2 => 5,
            3 => 4,
            4 => 3,
            5 => 3,
            _ => 4
        };

        private static DownItem MapNative(DlNative raw)
        {
            return new DownItem
            {
                Id = raw.Id,
                Name = Marshal.PtrToStringUTF8(raw.Name) ?? "Archivo",
                FilePath = Marshal.PtrToStringUTF8(raw.Path) ?? string.Empty,
                Url = Marshal.PtrToStringUTF8(raw.OriginUri) ?? string.Empty,
                State = MapState(raw.OpState),
                TotalBytes = raw.TotalSize,
                CurrentBytes = raw.CurSize
            };
        }

        public void Dispose()
        {
            NativeApi.SetDownloadCallbacks(null, null, null);
            _ = dlChan.Writer.TryComplete();
            cts.Cancel();
            cts.Dispose();
            http.Dispose();
        }
    }
}

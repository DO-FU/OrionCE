using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace OrionCE.Core
{
    public enum UiEvtKind
    {
        Progress,
        Loading,
        Url,
        Title,
        Favicon,
        NavState,
        Fullscreen,
        ProcessExit,
        CloseReq,
        PopupReady,
        OpenUrl,
        FormSubmit,
        Snapshot
    }

    public sealed record UiEvt(
        UiEvtKind Kind,
        long TabId,
        double Num = 0,
        bool Flag = false,
        bool Flag2 = false,
        string Text = "",
        string Extra = "",
        IntPtr Handle = default,
        byte[]? Data = null);

    public sealed class EventBus
    {
        private readonly Channel<UiEvt> evtChan;

        public EventBus()
        {
            // UNBOUNDED LOCK-FREE CHANNEL FOR NON-BLOCKING NATIVE TO UI EVENTS
            var opt = new UnboundedChannelOptions { SingleReader = true, SingleWriter = false };
            evtChan = Channel.CreateUnbounded<UiEvt>(opt);
        }

        public void Post(UiEvt evt)
        {
            _ = evtChan.Writer.TryWrite(evt);
        }

        public Task StartPump(Dispatcher disp, Action<UiEvt> onEvt, CancellationToken tok)
        {
            return Task.Run(async () =>
            {
                try
                {
                    var batch = new List<UiEvt>(64);
                    while (await evtChan.Reader.WaitToReadAsync(tok))
                    {
                        batch.Clear();
                        for (int i = 0; i < 64 && evtChan.Reader.TryRead(out var evt); i++)
                        {
                            // ONLY COLLAPSE ADJACENT PROGRESS EVENTS FOR THE SAME TAB.
                            if (evt.Kind == UiEvtKind.Progress && batch.Count > 0 &&
                                batch[^1].Kind == evt.Kind && batch[^1].TabId == evt.TabId)
                                batch[^1] = evt;
                            else batch.Add(evt);
                        }
                        await disp.InvokeAsync(() =>
                        {
                            foreach (var evt in batch) onEvt(evt);
                        }, DispatcherPriority.Normal, tok);
                    }
                }
                catch (OperationCanceledException)
                {
                    // SHUTDOWN CANCELLATION EXPECTED
                }
            }, tok);
        }

        public void Complete()
        {
            _ = evtChan.Writer.TryComplete();
        }
    }
}

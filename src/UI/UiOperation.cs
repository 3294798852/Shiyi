using System;
using System.Threading;
using System.Threading.Tasks;

namespace Shiyi
{
    // Request is checked before publishing results. Drivers receive Worker and run their cancellation callbacks off the UI thread.
    internal sealed class UiOperation
    {
        private readonly CancellationTokenSource request = new CancellationTokenSource();
        private readonly CancellationTokenSource worker = new CancellationTokenSource();
        private Task callbacks = Task.CompletedTask;
        internal CancellationToken Request { get; }
        internal CancellationToken Worker { get; }
        internal UiOperation()
        {
            Request = request.Token;
            Worker = worker.Token;
        }
        internal void Cancel()
        {
            if (Request.IsCancellationRequested) return;
            request.Cancel();
            callbacks = Task.Run(() => worker.Cancel());
        }
        internal IProgress<string> Progress(Action<string> display) => new StatusProgress(Request, display);
        private sealed class StatusProgress : IProgress<string>
        {
            private readonly SynchronizationContext ui = SynchronizationContext.Current ?? new SynchronizationContext();
            private readonly CancellationToken request;
            private readonly Action<string> display;
            private readonly object sync = new object();
            private string latest;
            private bool posted;
            internal StatusProgress(CancellationToken request, Action<string> display)
            {
                this.request = request;
                this.display = display;
            }
            public void Report(string value)
            {
                if (request.IsCancellationRequested) return;
                lock (sync)
                {
                    latest = value;
                    if (posted) return;
                    posted = true;
                }
                ui.Post(Deliver, null);
            }
            private void Deliver(object unused)
            {
                string value;
                lock (sync) { value = latest; posted = false; }
                if (!request.IsCancellationRequested) display(value);
            }
        }
        internal async Task Finish(Store store)
        {
            try { await callbacks.ConfigureAwait(false); }
            catch (AggregateException ex) { store.Diagnostic("last-error.txt", "取消设备或服务：" + ex.GetBaseException().GetType().FullName + Environment.NewLine + ex.StackTrace); }
            finally { worker.Dispose(); request.Dispose(); }
        }
    }
}

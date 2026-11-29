using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Shiyi;

internal static partial class Checks
{
    private sealed class PendingStatus : SynchronizationContext
    {
        internal int Count;
        internal Action Deliver;
        public override void Post(SendOrPostCallback callback, object state)
        {
            Count++;
            Deliver = () => callback(state);
        }
    }
    private static void SilenceSamples(byte[] wav)
    {
        for (int at = 12; at + 8 <= wav.Length;)
        {
            int bytes = BitConverter.ToInt32(wav, at + 4);
            if (bytes < 0 || bytes > wav.Length - at - 8) break;
            if (Encoding.ASCII.GetString(wav, at, 4) == "data") { Array.Clear(wav, at + 8, bytes); return; }
            at += 8 + bytes + (bytes & 1);
        }
        throw new InvalidDataException("No WAV data for the silent device test");
    }
    private static async Task InterruptChecks(string folder)
    {
        var store = new Store(folder);
        var op = new UiOperation();
        var queued = new PendingStatus();
        var previousContext = SynchronizationContext.Current;
        string visible = "";
        IProgress<string> progress;
        try { SynchronizationContext.SetSynchronizationContext(queued); progress = op.Progress(s => visible = s); }
        finally { SynchronizationContext.SetSynchronizationContext(previousContext); }
        for (int i = 0; i < 10000; i++) progress.Report(i.ToString());
        queued.Deliver();
        Require(queued.Count == 1 && visible == "9999", "10,000 progress updates occupy one UI message and display the latest value");
        using (var unblock = new ManualResetEventSlim())
        using (var entered = new ManualResetEventSlim())
        using (op.Worker.Register(() => { entered.Set(); unblock.Wait(3000); }))
        {
            var watch = Stopwatch.StartNew();
            op.Cancel();
            Require(watch.ElapsedMilliseconds < 200 && op.Request.IsCancellationRequested, "immediate invalidation with a blocking external callback");
            Require(entered.Wait(1000), "external cancellation callback started");
            var finished = op.Finish(store);
            Require(!finished.IsCompleted, "resource retirement waits off the UI thread");
            unblock.Set();
            await finished;
        }
        using (var net = new Transport())
        using (var models = new LocalModels(net, store))
        {
            var media = new MediaServices(net, store);
            byte[] wav = await media.Synthesize(string.Join(" ", Enumerable.Repeat("Read this sentence until playback stops.", 8)), "en", new Options(), CancellationToken.None);
            SilenceSamples(wav);
            using (var stop = new CancellationTokenSource())
            {
                var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var playback = MediaServices.Play(wav, stop.Token, () => started.TrySetResult(true));
                Require(await Task.WhenAny(started.Task, playback, Task.Delay(7000)) == started.Task, "native synthesized WAV reached Windows Playing state");
                await Task.Delay(200);
                var watch = Stopwatch.StartNew();
                stop.Cancel();
                double signalMs = watch.Elapsed.TotalMilliseconds;
                try { await playback; throw new InvalidOperationException("Playback ignored stop"); }
                catch (OperationCanceledException) { }
                Console.WriteLine($"NATIVE_AUDIO wav_bytes={wav.Length} cancel_ms={signalMs:F1} player_closed_ms={watch.Elapsed.TotalMilliseconds:F1}");
                Require(watch.ElapsedMilliseconds < 750, "canceled native player closed before the clip ended");
            }
            var natural = Stopwatch.StartNew();
            await MediaServices.Play(TestApi.TinyWav(320), CancellationToken.None);
            Require(natural.ElapsedMilliseconds >= 200 && natural.ElapsedMilliseconds < 3500, "next audio completed naturally on the same output");
            try { await MediaServices.Play(new byte[80], CancellationToken.None); throw new Exception("Malformed audio succeeded"); }
            catch (IOException) { Require(true, "decoder failure returns an actionable error"); }
            using (var stopped = new CancellationTokenSource())
            {
                stopped.Cancel();
                try { await MediaServices.Record(Task.CompletedTask, stopped.Token, () => throw new Exception("Canceled capture opened")); throw new Exception("Capture ignored cancellation"); }
                catch (OperationCanceledException) { Require(true, "canceled recording does not acquire the microphone"); }
                string source = Path.Combine(folder, "original.txt"), target = Path.Combine(folder, "result.txt");
                File.WriteAllText(source, "sensor"); File.WriteAllText(target, "existing");
                var o = new Options { Source = "en", Target = "zh-CN" };
                o.Terms.Add(new Term { From = "en", To = "zh-CN", Original = "sensor", Translation = "传感器" });
                try { await new DocumentTranslation(store, new Translator(net, models)).Translate(source, target, o, null, CancellationToken.None, stopped.Token); throw new Exception("Canceled export committed"); }
                catch (OperationCanceledException) { Require(File.ReadAllText(target) == "existing" && !Directory.EnumerateFiles(store.Work).Any(), "withdrawn UI request cannot commit an export"); }
            }
            if (File.Exists(LocalModels.DefaultExe))
            {
                string first = await models.Address("", CancellationToken.None);
                var release = models.StopAsync();
                string next = await models.Address("", CancellationToken.None);
                await release;
                using (var reply = await net.Client.GetAsync(next + "/api/version")) reply.EnsureSuccessStatusCode();
                await models.StopAsync();
                int port = new Uri(next).Port;
                Require(SpinWait.SpinUntil(() => !IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(p => p.Port == port), 2000),
                    "private Ollama retired, restarted and released its listener");
                Console.WriteLine("MODEL_LIFECYCLE first_port=" + new Uri(first).Port + " next_port=" + port);
            }
        }
    }
}

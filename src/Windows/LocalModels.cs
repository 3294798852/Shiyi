using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace Shiyi
{
    internal sealed class OwnedProcess : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct BasicLimits
        {
            public long ProcessTime, JobTime; public uint Flags;
            public UIntPtr MinWorkingSet, MaxWorkingSet; public uint MaxProcesses;
            public UIntPtr Affinity; public uint Priority, Scheduling;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct Limits
        {
            public BasicLimits Basic; public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
            public UIntPtr ProcessMemory, JobMemory, PeakProcess, PeakJob;
        }
        [DllImport("kernel32", SetLastError = true)] private static extern SafeFileHandle CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32", SetLastError = true)] private static extern bool SetInformationJobObject(SafeFileHandle job, int kind, ref Limits limits, int size);
        [DllImport("kernel32", SetLastError = true)] private static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);

        private readonly SafeFileHandle job;
        private readonly Process process;
        private readonly TaskCompletionSource<int> exit = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        private volatile string detail = "";
        public Task<int> Exit => exit.Task;
        public string Detail => detail;
        internal OwnedProcess(string exe, string args, IDictionary<string, string> environment = null)
        {
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
                throw new FileNotFoundException("请在设置中选择已安装的引擎程序。", exe);
            job = CreateJobObject(IntPtr.Zero, null);
            try
            {
                var limits = new Limits { Basic = new BasicLimits { Flags = 0x2000 } };
                if (job.IsInvalid || !SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf(typeof(Limits))))
                    throw new System.ComponentModel.Win32Exception();
                var info = new ProcessStartInfo(exe, args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardErrorEncoding = Encoding.UTF8,
                    StandardOutputEncoding = Encoding.UTF8
                };
                if (environment != null)
                    foreach (var pair in environment)
                        info.EnvironmentVariables[pair.Key] = pair.Value;
                process = new Process { StartInfo = info, EnableRaisingEvents = true };
                process.Exited += (s, e) => { try { exit.TrySetResult(process.ExitCode); } catch (InvalidOperationException) { exit.TrySetCanceled(); } };
                process.ErrorDataReceived += (s, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) detail = e.Data.Length <= 400 ? e.Data : e.Data.Substring(0, 400); };
                process.OutputDataReceived += (s, e) => { };
                process.Start();
                if (!AssignProcessToJobObject(job, process.Handle) && !process.HasExited)
                {
                    var error = new System.ComponentModel.Win32Exception();
                    process.Kill();
                    throw error;
                }
                process.BeginErrorReadLine();
                process.BeginOutputReadLine();
            }
            catch { job.Dispose(); process?.Dispose(); throw; }
        }
        internal static string Quote(string value)
        {
            return "\"" + Regex.Replace(value, "(\\\\*)(\"|$)", m =>
                new string('\\', m.Groups[1].Length * 2) + (m.Groups[2].Value == "\"" ? "\\\"" : "")) + "\"";
        }
        internal static async Task Run(string exe, string args, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using (var child = new OwnedProcess(exe, args))
            using (token.Register(child.job.Dispose))
            {
                int code = await child.Exit.ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (code != 0)
                    throw new InvalidOperationException($"本地引擎退出（{code}）。{child.Detail}");
            }
        }
        public void Dispose()
        {
            job.Dispose();
            process.Dispose();
        }
    }

    internal sealed class LocalModels : IDisposable
    {
        private readonly object sync = new object();
        private readonly Transport net;
        private readonly Store store;
        private sealed class Session
        {
            internal OwnedProcess Server;
            internal string Address;
            internal bool Ready;
            internal volatile bool Retired;
        }
        private Session current;
        private Task releasing = Task.CompletedTask;
        private bool disposed;
        internal LocalModels(Transport net, Store store)
        {
            this.net = net;
            this.store = store;
        }
        internal static string DefaultExe => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ollama", "ollama.exe");
        internal async Task<string> Address(string exe, CancellationToken token)
        {
            OwnedProcess child;
            string url;
            Session session;
            Task previous;
            lock (sync)
            {
                if (disposed) throw new ObjectDisposedException(nameof(LocalModels));
                session = current ?? (current = new Session());
                previous = releasing;
            }
            await previous.ConfigureAwait(false);
            lock (session)
            {
                token.ThrowIfCancellationRequested();
                if (session.Retired) throw new OperationCanceledException();
                if (session.Server == null || session.Server.Exit.IsCompleted)
                {
                    session.Server?.Dispose();
                    var listener = new TcpListener(IPAddress.Loopback, 0);
                    listener.Start();
                    int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                    listener.Stop();
                    session.Address = "http://127.0.0.1:" + port;
                    Directory.CreateDirectory(store.Models);
                    var env = new Dictionary<string, string> { ["OLLAMA_HOST"] = "127.0.0.1:" + port, ["OLLAMA_MODELS"] = store.Models, ["OLLAMA_KEEP_ALIVE"] = "60s", ["OLLAMA_NO_CLOUD"] = "1" };
                    session.Server = new OwnedProcess(string.IsNullOrWhiteSpace(exe) ? DefaultExe : exe, "serve", env);
                    session.Ready = false;
                }
                child = session.Server;
                url = session.Address;
                if (session.Ready)
                    return url;
            }
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed < TimeSpan.FromSeconds(25))
            {
                token.ThrowIfCancellationRequested();
                if (session.Retired) throw new OperationCanceledException();
                if (child.Exit.IsCompleted)
                    throw new InvalidOperationException("Ollama 启动失败。" + child.Detail);
                try
                {
                    using (var response = await net.Client.GetAsync(url + "/api/version", token).ConfigureAwait(false))
                    {
                        if (response.IsSuccessStatusCode)
                        {
                            lock (session)
                            {
                                if (session.Retired || session.Server != child) throw new OperationCanceledException();
                                session.Ready = true;
                            }
                            return url;
                        }
                    }
                }
                catch (HttpRequestException) { }
                await Task.Delay(100, token).ConfigureAwait(false);
            }
            Task release;
            lock (session) release = session.Server == child ? Retire(session) : Task.CompletedTask;
            await release.ConfigureAwait(false);
            throw new TimeoutException("Ollama 启动后未就绪，请确认程序路径并查看运行环境。");
        }
        private sealed class ProgressRow
        {
            public string status
            {
                get; set;
            }
            public string error
            {
                get; set;
            }
            public long total
            {
                get; set;
            }
            public long completed
            {
                get; set;
            }
        }
        internal async Task Pull(Options o, IProgress<string> progress, CancellationToken token)
        {
            string url = await Address(o.OllamaExe, token).ConfigureAwait(false);
            using (var request = Transport.Request(HttpMethod.Post, url + "/api/pull"))
            {
                request.Content = Transport.Body(new
                {
                    model = o.LocalModel,
                    stream = true
                });
                using (var response = await net.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
                using (token.Register(response.Dispose))
                {
                    response.EnsureSuccessStatusCode();
                    using (var reader = new StreamReader(await response.Content.ReadAsStreamAsync().ConfigureAwait(false)))
                    {
                        string line;
                        bool complete = false;
                        while ((line = await reader.ReadLineAsync().ConfigureAwait(false)) != null)
                        {
                            token.ThrowIfCancellationRequested();
                            var row = Json.Read<ProgressRow>(line);
                            if (!string.IsNullOrEmpty(row.error))
                                throw new InvalidOperationException(row.error);
                            complete = row.status == "success";
                            progress?.Report(row.total > 0 ? $"{row.status}　{row.completed * 100 / row.total}%" : row.status);
                        }
                        token.ThrowIfCancellationRequested();
                        if (!complete)
                            throw new IOException("模型下载中断。可再次下载以继续。");
                    }
                }
            }
        }
        internal async Task Delete(Options o, CancellationToken token)
        {
            string url = await Address(o.OllamaExe, token).ConfigureAwait(false);
            using (var request = Transport.Request(HttpMethod.Delete, url + "/api/delete"))
            {
                request.Content = Transport.Body(new
                {
                    model = o.LocalModel
                });
                using (await net.Send(request, token).ConfigureAwait(false))
                {
                }
            }
        }
        private Task Retire(Session expected)
        {
            lock (sync)
            {
                var old = current;
                if (old == null || (expected != null && old != expected)) return releasing;
                current = null;
                old.Retired = true;
                var release = Task.Run(() => { lock (old) old.Server?.Dispose(); });
                releasing = releasing.Status == TaskStatus.RanToCompletion ? release : Task.WhenAll(releasing, release);
                return releasing;
            }
        }
        internal Task StopAsync() => Retire(null);
        internal void Stop() => StopAsync().GetAwaiter().GetResult();
        public void Dispose()
        {
            lock (sync) disposed = true;
            Stop();
        }
    }
}

using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;

internal static class ModelFixture
{
    // Launched by the real model owner, in its Windows job, for a deterministic interrupted transfer.
    internal static int Serve()
    {
        string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "../../../../../.build/check-runs")) + Path.DirectorySeparatorChar;
        string modelDir = Environment.GetEnvironmentVariable("OLLAMA_MODELS");
        if (modelDir == null || !Path.GetFullPath(modelDir).StartsWith(root, StringComparison.OrdinalIgnoreCase)) return 2;
        if (!Uri.TryCreate("http://" + Environment.GetEnvironmentVariable("OLLAMA_HOST"), UriKind.Absolute, out var address) || address.Host != "127.0.0.1") return 2;
        using (var listener = new HttpListener())
        {
            listener.Prefixes.Add(address.GetLeftPart(UriPartial.Authority) + "/");
            listener.Start();
            for (;;)
            {
                var request = listener.GetContext();
                if (request.Request.Url.AbsolutePath == "/api/pull")
                {
                    request.Response.SendChunked = true;
                    var row = Encoding.UTF8.GetBytes("{\"status\":\"测试下载\",\"completed\":1,\"total\":10}\n");
                    request.Response.OutputStream.Write(row, 0, row.Length);
                    request.Response.OutputStream.Flush();
                    Thread.Sleep(Timeout.Infinite);
                }
                else
                {
                    var version = Encoding.UTF8.GetBytes("{\"version\":\"fixture\"}");
                    request.Response.ContentLength64 = version.Length;
                    request.Response.OutputStream.Write(version, 0, version.Length);
                    request.Response.Close();
                }
            }
        }
    }
}

using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Shiyi
{
    internal sealed class Transport : IDisposable
    {
        internal readonly HttpClient Client;
        internal Transport(HttpMessageHandler handler = null)
        {
            Client = new HttpClient(handler ?? new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                UseCookies = false,
                AllowAutoRedirect = false
            })
            {
                Timeout = Timeout.InfiniteTimeSpan
            };
        }
        internal static HttpRequestMessage Request(HttpMethod method, string url, string key = "")
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
                throw new ArgumentException("请在设置中填写完整的 HTTP 或 HTTPS 接口地址。");
            var request = new HttpRequestMessage(method, uri);
            if (!string.IsNullOrEmpty(key))
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            request.Headers.UserAgent.ParseAdd("Shiyi/0.1");
            return request;
        }
        internal static StringContent Body(object value) => new StringContent(Json.Write(value), Encoding.UTF8, "application/json");
        internal async Task<HttpResponseMessage> Send(HttpRequestMessage request, CancellationToken token, int timeoutSeconds = 180)
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
                try
                {
                    var response = await Client.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token).ConfigureAwait(false);
                    if (response.IsSuccessStatusCode)
                        return response;
                    using (response)
                    {
                        string reason = response.StatusCode == (HttpStatusCode)429 ? "请求额度或频率已达服务限制" : response.ReasonPhrase;
                        throw new HttpRequestException($"{request.RequestUri.Host} 返回 HTTP {(int)response.StatusCode}（{reason}）。");
                    }
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    throw new TimeoutException($"{request.RequestUri.Host} 在 {timeoutSeconds} 秒内未完成请求。");
                }
            }
        }
        internal async Task<T> Read<T>(HttpRequestMessage request, CancellationToken token)
        {
            using (request)
            using (var response = await Send(request, token).ConfigureAwait(false))
            {
                string content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                try
                {
                    return Json.Read<T>(content);
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
                {
                    throw new InvalidDataException("服务响应的 JSON 格式与所选协议不匹配。", ex);
                }
            }
        }
        internal Task<T> Post<T>(string url, object data, CancellationToken token, string key = "")
        {
            var request = Request(HttpMethod.Post, url, key);
            request.Content = Body(data);
            return Read<T>(request, token);
        }
        internal static string Required(string value, string field)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new InvalidDataException($"服务未返回有效的 {field}。");
            return value.Trim();
        }
        public void Dispose() => Client.Dispose();
    }
}

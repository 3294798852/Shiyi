using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

internal sealed class AzureFixture : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        Checks.Require(request.Headers.GetValues("Ocp-Apim-Subscription-Key").Single() == "fixture-only", "speech resource authentication");
        var uri = request.RequestUri;
        if (uri.Host == "eastus.stt.speech.microsoft.com" && uri.AbsolutePath == "/speech/recognition/conversation/cognitiveservices/v1")
        {
            var bytes = await request.Content.ReadAsByteArrayAsync();
            Checks.Require(uri.Query == "?language=en-US" && Encoding.ASCII.GetString(bytes, 0, 4) == "RIFF" &&
                request.Content.Headers.ContentType.Parameters.Any(p => p.Name == "samplerate" && p.Value == "16000"), "Azure short-audio endpoint and PCM payload");
            return Json("{\"RecognitionStatus\":\"Success\",\"DisplayText\":\"sample speech\"}");
        }
        if (uri.Host != "eastus.tts.speech.microsoft.com")
            throw new Exception("unexpected speech host");
        if (uri.AbsolutePath == "/cognitiveservices/voices/list")
            return Json("[{\"ShortName\":\"en-US-JennyNeural\",\"Locale\":\"en-US\"}]");
        var xml = XElement.Parse(await request.Content.ReadAsStringAsync());
        var voice = xml.Elements().Single();
        Checks.Require(uri.AbsolutePath == "/cognitiveservices/v1" && (string)voice.Attribute("name") == "en-US-JennyNeural"
            && voice.Value == "Hello & welcome." && request.Headers.GetValues("X-Microsoft-OutputFormat").Single() == "riff-24khz-16bit-mono-pcm", "SSML voice, lossless text escaping and output format");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(TestApi.TinyWav()) };
    }
    private static HttpResponseMessage Json(string content) => new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = new StringContent(content, Encoding.UTF8, "application/json")
    };
}

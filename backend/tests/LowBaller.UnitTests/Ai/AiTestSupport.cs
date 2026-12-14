using System.Net;
using System.Text;
using LowBaller.Infrastructure.Ai.Runtime;
using Microsoft.Extensions.Options;

namespace LowBaller.UnitTests.Ai;

internal sealed class StaticOptionsMonitor<T>(T value) : IOptionsMonitor<T>
{
    public T CurrentValue { get; set; } = value;

    public T Get(string? name) => CurrentValue;

    public IDisposable? OnChange(Action<T, string?> listener) => null;
}

internal sealed class FactoryFor(HttpMessageHandler handler) : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
}

/// <summary>A tiny Ollama stand-in: answers /api/version only while "running", lists models, streams pulls.</summary>
internal sealed class FakeOllama : HttpMessageHandler
{
    public bool Running { get; set; }

    public List<string> Models { get; } = [];

    public List<string> Calls { get; } = [];

    public HttpStatusCode GenerateStatus { get; set; } = HttpStatusCode.OK;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        Calls.Add($"{request.Method} {path}");
        if (!Running)
        {
            throw new HttpRequestException("Connection refused");
        }

        return Task.FromResult(path switch
        {
            "/api/version" => Json("""{"version":"0.20.0"}"""),
            "/api/tags" => Json("{\"models\":[" + string.Join(',', Models.Select(m => $"{{\"name\":\"{m}\",\"model\":\"{m}\"}}")) + "]}"),
            "/api/pull" => Pull(request),
            "/api/generate" => new HttpResponseMessage(GenerateStatus) { Content = new StringContent(GenerateStatus == HttpStatusCode.OK ? "{\"done\":true}" : "{\"error\":\"out of memory\"}") },
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
    }

    private HttpResponseMessage Pull(HttpRequestMessage request)
    {
        Models.Add("qwen3.5:4b");
        return Json("""
            {"status":"pulling manifest"}
            {"status":"pulling abc","total":1000,"completed":500}
            {"status":"pulling abc","total":1000,"completed":1000}
            {"status":"success"}
            """);
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}

internal sealed class FakeLauncher(FakeOllama ollama, bool startsServer = true) : IOllamaProcessLauncher
{
    public int Starts { get; private set; }

    public IReadOnlyDictionary<string, string>? Environment { get; private set; }

    public FakeProcess? Last { get; private set; }

    public IOllamaProcess Start(string executablePath, IReadOnlyDictionary<string, string> environment)
    {
        Starts++;
        Environment = environment;
        ollama.Running = startsServer;
        Last = new FakeProcess(ollama, exitsAtOnce: !startsServer);
        return Last;
    }
}

internal sealed class FakeProcess(FakeOllama ollama, bool exitsAtOnce) : IOllamaProcess
{
    public bool Stopped { get; private set; }

    public bool HasExited => Stopped || exitsAtOnce;

    public void Stop()
    {
        Stopped = true;
        ollama.Running = false;
    }

    public void Dispose()
    {
    }
}

using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claupet.Tests;

/// <summary>Hace de claupet-link: contesta lo que se le diga y guarda lo que le piden.</summary>
sealed class FakePhoneChannel : IExtensionChannel
{
    public readonly List<(string Method, string Parameters)> Calls = [];
    public readonly Dictionary<string, string> Replies = [];
    /// <summary>Lo que contesta la prueba cuando quiere, en vez de al momento.</summary>
    public readonly Dictionary<string, TaskCompletionSource<string>> Later = [];
    public JsonRpcConnection.RequestHandler Ask = null!;
    public Action<string, JsonElement> Tell = null!;

    public Task<JsonElement> CallAsync(string method, JsonNode? parameters, CancellationToken cancel, Action<JsonElement>? onProgress = null, TimeSpan? timeout = null)
    {
        Calls.Add((method, parameters?.ToJsonString() ?? ""));
        if (Later.TryGetValue(method, out var later)) return Wait(later);
        return Replies.GetValueOrDefault(method, "null") is "error"
            ? Task.FromException<JsonElement>(new JsonRpcException(JsonRpcException.InternalError, "no"))
            : Task.FromResult(Json(Replies.GetValueOrDefault(method, "null")));
    }

    static async Task<JsonElement> Wait(TaskCompletionSource<string> later) => Json(await later.Task);

    static JsonElement Json(string text)
    {
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.Clone();
    }

    public Task NotifyAsync(string method, JsonNode? parameters) => Task.CompletedTask;
    public bool Alive => true;
    public event Action<string>? Stopped;
    public void Fail(string reason) => Stopped?.Invoke(reason);
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claupet.Tests;

/// <summary>Lo que Claupet y claupet-link se dicen.</summary>
public sealed class PhoneLinkTests
{
    /// <summary>Hace de claupet-link: contesta lo que se le diga y guarda lo que le piden.</summary>
    sealed class Fake : IExtensionChannel
    {
        public readonly List<(string Method, string Parameters)> Calls = [];
        public readonly Dictionary<string, string> Replies = [];
        public JsonRpcConnection.RequestHandler Ask = null!;
        public Action<string, JsonElement> Tell = null!;

        public Task<JsonElement> CallAsync(string method, JsonNode? parameters, CancellationToken cancel, Action<JsonElement>? onProgress = null, TimeSpan? timeout = null)
        {
            Calls.Add((method, parameters?.ToJsonString() ?? ""));
            return Task.FromResult(Json(Replies.GetValueOrDefault(method, "null")));
        }

        public Task NotifyAsync(string method, JsonNode? parameters) => Task.CompletedTask;
        public bool Alive => true;
        public event Action<string>? Stopped;
        public void Fail(string reason) => Stopped?.Invoke(reason);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    static JsonElement Json(string text)
    {
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.Clone();
    }

    readonly Fake _fake = new();
    readonly List<(string Phone, string Request)> _asked = [];
    readonly PhoneLink _link;

    public PhoneLinkTests() => _link = new PhoneLink(
        (phone, request) => { _asked.Add((phone, request.GetRawText())); return Task.FromResult(PhoneReply.Done); },
        (ask, tell) => { (_fake.Ask, _fake.Tell) = (ask, tell); return _fake; });

    [Fact]
    public async Task LoQuePideUnTeléfonoVaYVuelve()
    {
        var reply = await _fake.Ask("phone.request", Json("""{"phone":"t1","request":{"type":"close_session","session":"s"}}"""), default);

        Assert.Equal("done", (string?)reply);
        Assert.Equal(("t1", """{"type":"close_session","session":"s"}"""), Assert.Single(_asked));
        var error = await Assert.ThrowsAsync<JsonRpcException>(() => _fake.Ask("settings.read", Json("{}"), default));
        Assert.Equal(JsonRpcException.MethodNotFound, error.Code);
    }

    [Fact]
    public async Task ElCódigoYLosTeléfonosSeLeen()
    {
        _fake.Replies["code.show"] = """{"code":3,"qr":"claupet:1:a:b","digits":"12345678"}""";
        _fake.Replies["phones.list"] = """[{"id":"t1","name":"Pixel","since":1798000000}]""";

        Assert.Equal(new PairingCode(3, "claupet:1:a:b", "12345678"), await _link.ShowCodeAsync(TimeSpan.FromMinutes(2)));
        Assert.Equal(new PairedPhone("t1", "Pixel", DateTimeOffset.FromUnixTimeSeconds(1798000000)), Assert.Single(await _link.PhonesAsync()));
        await _link.RemoveAsync("t1");
        Assert.Equal([("code.show", """{"seconds":120}"""), ("phones.list", ""), ("phones.remove", """{"id":"t1"}""")], _fake.Calls);
    }

    [Fact]
    public void LosAvisosLlegan()
    {
        PhoneCandidate? candidate = null;
        var heard = new List<string>();
        _link.Candidate += c => candidate = c;
        _link.CodeGone += code => heard.Add("código " + code);
        _link.PhonesChanged += () => heard.Add("teléfonos");
        _link.Stopped += heard.Add;

        _fake.Tell("ready", Json("""{"id":"x","addresses":[]}"""));
        _fake.Tell("candidate", Json("""{"code":3,"id":"t1","name":"Pixel","words":["mar","luz","pan","sol"]}"""));
        _fake.Tell("code.gone", Json("""{"code":4}"""));
        _fake.Tell("phones.changed", Json("{}"));
        _fake.Fail("se cayó");

        Assert.Equal((3L, "Pixel", "mar luz pan sol"), (candidate!.Code, candidate.Name, string.Join(' ', candidate.Words)));
        Assert.Equal(["código 4", "teléfonos", "se cayó"], heard);
    }
}

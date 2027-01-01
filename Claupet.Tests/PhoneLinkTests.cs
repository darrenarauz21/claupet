using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claupet.Tests;

/// <summary>Lo que Claupet y claupet-link se dicen.</summary>
public sealed class PhoneLinkTests
{
    static JsonElement Json(string text)
    {
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.Clone();
    }

    readonly FakePhoneChannel _fake = new();
    readonly List<(string Phone, string Request)> _asked = [];
    IReadOnlyList<PhoneFile>? _files;
    readonly PhoneLink _link;

    public PhoneLinkTests() => _link = new PhoneLink(
        (phone, request, files) => { _asked.Add((phone, request.GetRawText())); _files = files; return Task.FromResult(PhoneReply.Done); },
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
    public async Task LoQueAdjuntaUnTeléfonoLlegaConSuPedido()
    {
        await _fake.Ask("phone.request", Json("""{"phone":"t1","request":{"type":"send_message"}}"""), default);
        Assert.Null(_files); // el claupet-link de antes

        await _fake.Ask("phone.request", Json("""{"phone":"t1","request":{"type":"send_message"},"files":[{"path":"a/1.jpg","name":"Foto 1.jpg","image":"image/jpeg"},{"path":"a/2.pdf","name":"2.pdf","image":null}]}"""), default);
        Assert.Equal([new PhoneFile("a/1.jpg", "Foto 1.jpg", "image/jpeg"), new PhoneFile("a/2.pdf", "2.pdf")], _files);
    }

    [Fact]
    public async Task ElCódigoYLosTeléfonosSeLeen()
    {
        _fake.Replies["code.show"] = """{"code":3,"qr":"claupet:1:a:b"}""";
        _fake.Replies["phones.list"] = """[{"id":"t1","name":"Pixel","since":1798000000}]""";

        Assert.Equal(new PairingCode(3, "claupet:1:a:b"), await _link.ShowCodeAsync(TimeSpan.FromMinutes(2)));
        Assert.Equal(new PairedPhone("t1", "Pixel", DateTimeOffset.FromUnixTimeSeconds(1798000000)), Assert.Single(await _link.PhonesAsync()));
        await _link.RemoveAsync("t1");
        Assert.Equal([("code.show", """{"seconds":120}"""), ("phones.list", ""), ("phones.remove", """{"id":"t1"}""")], _fake.Calls);
    }

    [Fact]
    public void SoloEscuchaFueraDelEquipoSiHayServidor()
    {
        Assert.Equal([Path.Combine("d", "vinculos"), Environment.MachineName, "127.0.0.1:0"], PhoneLink.Arguments("d", null));
        Assert.Equal([Path.Combine("d", "vinculos"), Environment.MachineName, "0.0.0.0:0", "https://s/#k"], PhoneLink.Arguments("d", "https://s/#k"));
    }

    [Fact]
    public void LosAvisosLlegan()
    {
        PhoneCandidate? candidate = null;
        var heard = new List<string>();
        _link.Candidate += c => candidate = c;
        _link.CodeGone += code => heard.Add("código " + code);
        _link.CodeDigits += (code, digits) => heard.Add($"cifras {code} {digits}");
        _link.PhonesChanged += () => heard.Add("teléfonos");
        _link.Watched += sessions => heard.Add("miran " + string.Join(' ', sessions));
        _link.SheetsWatched += (kind, ids) => heard.Add($"miran {kind} " + string.Join(' ', ids));
        _link.GalleryWatched += watched => heard.Add("galería " + watched);
        _link.MakerWatched += watched => heard.Add("crear " + watched);
        _link.Stopped += heard.Add;

        _fake.Tell("ready", Json("""{"id":"x","addresses":[]}"""));
        _fake.Tell("candidate", Json("""{"code":3,"id":"t1","name":"Pixel","words":["mar","luz","pan","sol"]}"""));
        _fake.Tell("code.digits", Json("""{"code":3,"digits":"12345678"}"""));
        _fake.Tell("code.digits", Json("""{"code":3,"digits":"1234"}"""));
        _fake.Tell("code.gone", Json("""{"code":4}"""));
        _fake.Tell("phones.changed", Json("{}"));
        _fake.Tell("sessions.watched", Json("""{"sessions":["a","b"]}"""));
        _fake.Tell("sessions.watched", Json("{}"));
        _fake.Tell("plans.watched", Json("""{"plans":["p1"]}"""));
        _fake.Tell("canvases.watched", Json("""{"canvases":["c1","c2"]}"""));
        _fake.Tell("canvases.watched", Json("""{"canvases":7}"""));
        // Mal formados: se ignoran enteros.
        foreach (var words in new[] { """["mar",7,"pan","sol"]""", """["mar",null,{},[]]""", """["mar","\ud800","pan","sol"]""" })
            _fake.Tell("candidate", Json($$"""{"code":9,"id":"t9","name":"Pixel","words":{{words}}}"""));
        _fake.Tell("sessions.watched", Json("""{"sessions":["a",7]}"""));
        _fake.Tell("plans.watched", Json("""{"plans":[null]}"""));
        _fake.Tell("gallery.watched", Json("""{"gallery":[1]}"""));
        _fake.Tell("candidate", Json("""[3]"""));
        _fake.Tell("gallery.watched", Json("""{"gallery":["gallery"]}"""));
        _fake.Tell("gallery.watched", Json("""{"gallery":[]}"""));
        _fake.Tell("maker.watched", Json("""{"maker":["maker"]}"""));
        _fake.Fail("se cayó");

        Assert.Equal((3L, "t1", "Pixel", "mar luz pan sol"), (candidate!.Code, candidate.Id, candidate.Name, string.Join(' ', candidate.Words)));
        Assert.Equal(["cifras 3 12345678", "código 4", "teléfonos", "miran a b", "miran plan p1", "miran canvas c1 c2", "galería True", "galería False", "crear True", "se cayó"], heard);
    }

    [Fact]
    public async Task UnPlanYUnCanvasVanConSuId()
    {
        await _link.PublishSheetAsync(PhoneSheet.Plan, "p1", new JsonObject { ["title"] = "a" });
        await _link.PublishSheetAsync(PhoneSheet.Canvas, "c1", new JsonObject { ["title"] = "b" });
        Assert.Equal([("plan.publish", """{"title":"a","id":"p1"}"""), ("canvas.publish", """{"title":"b","id":"c1"}""")], _fake.Calls);
    }

    [Fact]
    public async Task LosTemasVanEnteros()
    {
        await _link.PublishGalleryAsync(new JsonObject { ["worn"] = "mar" });
        await _link.PublishMakerAsync(new JsonObject { ["quality"] = "alta" });
        Assert.Equal([("gallery.publish", """{"worn":"mar"}"""), ("maker.publish", """{"quality":"alta"}""")], _fake.Calls);
    }

    [Fact]
    public async Task LoQueSeDiceEnUnaSesiónVaConSuClave()
    {
        await _link.PublishTalkAsync("s1", new JsonObject { ["items"] = new JsonArray(), ["earlier"] = false });
        Assert.Equal(("talk.publish", """{"items":[],"earlier":false,"session":"s1"}"""), _fake.Calls[^1]);
    }
}

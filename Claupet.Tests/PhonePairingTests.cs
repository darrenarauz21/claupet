using System.Text.Json;

namespace Claupet.Tests;

/// <summary>Vincular un teléfono desde el equipo: los pasos y lo que pasa cuando algo llega tarde o se cancela.</summary>
public sealed class PhonePairingTests
{
    static readonly DateTimeOffset Now = new(2026, 12, 30, 9, 0, 0, DateTimeOffset.Now.Offset);

    readonly FakePhoneChannel _fake = new();
    readonly PhonePairing _pairing;
    readonly List<string> _steps = [];
    bool _runs = true;

    public PhonePairingTests()
    {
        var link = new PhoneLink((_, _, _) => Task.FromResult(PhoneReply.Done), (ask, tell) => { (_fake.Ask, _fake.Tell) = (ask, tell); return _fake; });
        _pairing = new PhonePairing(() => _runs ? link : null, () => _steps.Add(_pairing!.Step), () => Now);
        link.Candidate += _pairing.Arrived;
        link.CodeGone += _pairing.Gone;
        link.CodeDigits += _pairing.Typed;
        Code(1);
        _fake.Replies["phones.list"] = "[]";
    }

    void Code(int code) => _fake.Replies["code.show"] = $$"""{"code":{{code}},"qr":"claupet:1:a:b"}""";

    void Tell(string method, string parameters)
    {
        using var doc = JsonDocument.Parse(parameters);
        _fake.Tell(method, doc.RootElement.Clone());
    }

    void Arrives(int code = 1) => Tell("candidate", $$"""{"code":{{code}},"id":"t1","name":"Pixel","words":["faro","mango","tejado","río"]}""");

    List<string> Called => [.. _fake.Calls.Select(c => c.Method)];

    static string Phones(params (string Id, DateTimeOffset Since)[] phones) =>
        JsonSerializer.Serialize(phones.Select(p => new { id = p.Id, name = p.Id, since = p.Since.ToUnixTimeSeconds() }));

    [Fact]
    public async Task DelCódigoAlVínculo()
    {
        await _pairing.ShowAsync();
        Assert.Null(_pairing.View().Digits); // sin servidor no servirían
        Tell("code.digits", """{"code":7,"digits":"00000000"}"""); // de otro código
        Tell("code.digits", """{"code":1,"digits":"48271936"}""");
        var shown = _pairing.View();
        Assert.Equal((PhoneStep.Code, "claupet:1:a:b", "48271936", Now.AddMinutes(2).ToUnixTimeMilliseconds()), (shown.Step, shown.Qr, shown.Digits, shown.Until));

        Arrives();
        var words = _pairing.View();
        Assert.Equal(("Pixel", "faro mango tejado río"), (words.Name, string.Join(' ', words.Words!)));
        Assert.Null(words.Qr); // ya se usó: no se sigue mostrando

        _fake.Later["candidate.accept"] = new();
        var accepting = _pairing.AcceptAsync();
        Assert.Equal(PhoneStep.Waiting, _pairing.Step);
        Assert.Equal(words.Words, _pairing.View().Words);

        _fake.Replies["phones.list"] = Phones(("t1", Now));
        _fake.Later["candidate.accept"].SetResult("null");
        await accepting.WaitAsync(Espera.Tope);
        var paired = _pairing.View();
        Assert.Equal((PhoneStep.Paired, "Pixel", "t1"), (paired.Step, paired.Name, paired.New));
        Assert.Equal("t1", Assert.Single(paired.Phones).Id);
        Assert.False(_pairing.Active);
        Assert.Equal([PhoneStep.Preparing, PhoneStep.Code, PhoneStep.Code, PhoneStep.Words, PhoneStep.Waiting, PhoneStep.Paired], _steps);

        await _pairing.HideAsync();
        Assert.Equal((PhoneStep.Idle, (string?)null), (_pairing.Step, _pairing.View().New));
    }

    [Fact]
    public async Task CancelarDespuésDeAceptarDejaFueraAlTeléfono()
    {
        await _pairing.ShowAsync();
        Arrives();
        _fake.Later["candidate.accept"] = new();
        var accepting = _pairing.AcceptAsync();

        await _pairing.HideAsync();
        Assert.Contains("candidate.refuse", Called);
        Assert.Equal(PhoneStep.Idle, _pairing.Step);

        // El teléfono aceptó en ese mismo instante: se quita.
        _fake.Later["candidate.accept"].SetResult("null");
        await accepting.WaitAsync(Espera.Tope);
        Assert.Contains(("phones.remove", """{"id":"t1"}"""), _fake.Calls);
        Assert.Equal(PhoneStep.Idle, _pairing.Step);
    }

    [Fact]
    public async Task LoDeUnCódigoAnteriorNoCuenta()
    {
        await _pairing.ShowAsync();
        Code(2);
        await _pairing.ShowAsync();
        Arrives(code: 1);
        Tell("code.gone", """{"code":1}""");
        Assert.Equal(PhoneStep.Code, _pairing.Step);

        Tell("code.gone", """{"code":2}""");
        Assert.Equal(PhoneStep.Expired, _pairing.Step);
        Arrives(code: 2);
        Assert.Equal(PhoneStep.Expired, _pairing.Step);
    }

    [Fact]
    public async Task OcultarloMientrasSePreparaNoLoMuestraDespués()
    {
        _fake.Later["code.show"] = new();
        var showing = _pairing.ShowAsync();
        Assert.True(_pairing.Active);
        await _pairing.HideAsync();
        _fake.Later["code.show"].SetResult(_fake.Replies["code.show"]);
        await showing.WaitAsync(Espera.Tope);

        Assert.Equal(PhoneStep.Idle, _pairing.Step);
        Assert.Equal(["code.show", "code.hide"], Called);
    }

    [Fact]
    public async Task LasFormasDeNoVincularse()
    {
        await _pairing.ShowAsync();
        await _pairing.AcceptAsync(); // todavía no llegó nadie
        Assert.Equal(PhoneStep.Code, _pairing.Step);

        Arrives();
        await _pairing.RejectAsync();
        Assert.Equal((PhoneStep.Mismatch, "candidate.refuse"), (_pairing.Step, Called[^1]));

        await _pairing.ShowAsync();
        Arrives();
        _fake.Replies["candidate.accept"] = "error";
        await _pairing.AcceptAsync();
        Assert.Equal(PhoneStep.Failed, _pairing.Step);

        await _pairing.ShowAsync();
        _pairing.Lost();
        Assert.Equal(PhoneStep.Error, _pairing.Step);

        _runs = false;
        await _pairing.ShowAsync();
        Assert.Equal(PhoneStep.Error, _pairing.Step);
        Assert.Null(_pairing.Phones); // no se sabe: no es lo mismo que no tener ninguno
    }

    [Fact]
    public async Task LaListaDiceDesdeCuándoYSeQuita()
    {
        _fake.Replies["phones.list"] = Phones(("hoy", Now), ("antes", Now.AddDays(-18)), ("otro", Now.AddYears(-1)));
        Assert.True(await _pairing.RefreshAsync());
        Assert.Equal([L.T("Vinculado hoy"), L.T("Vinculado el {0:M}", Now.AddDays(-18).DateTime), L.T("Vinculado el {0:d}", Now.AddYears(-1).DateTime)],
            _pairing.View().Phones.Select(p => p.Since));

        _fake.Replies["phones.list"] = "[]";
        await _pairing.RemoveAsync("hoy");
        Assert.Contains(("phones.remove", """{"id":"hoy"}"""), _fake.Calls);
        Assert.Empty(_pairing.Phones!);

        _fake.Replies["phones.list"] = "error";
        Assert.False(await _pairing.RefreshAsync());
    }

    [Fact]
    public async Task SiQuitarloNoSeGuardaSeDiceHastaLograrlo()
    {
        _fake.Replies["phones.list"] = Phones(("Pixel", Now));
        await _pairing.RefreshAsync();
        // claupet-link ya lo dejó fuera, pero no pudo guardarlo: volvería al reiniciar.
        (_fake.Replies["phones.list"], _fake.Replies["phones.remove"]) = ("[]", "error");
        await _pairing.RemoveAsync("Pixel");
        Assert.Empty(_pairing.Phones!);
        Assert.Equal("Pixel", _pairing.View().Unsaved?.Name);
        await _pairing.RemoveAsync("Pixel");
        Assert.Equal("Pixel", _pairing.View().Unsaved?.Name);

        _fake.Replies["phones.remove"] = "null";
        await _pairing.RemoveAsync("Pixel");
        Assert.Null(_pairing.View().Unsaved);

        _runs = false; // sin claupet-link tampoco se quitó
        await _pairing.RemoveAsync("otro");
        Assert.Equal("otro", _pairing.View().Unsaved?.Id);
    }

    [Fact]
    public void LaSecciónSoloEstáSiSeAtiendenTeléfonos()
    {
        Assert.DoesNotContain(SettingsPages.Build(new SettingsState()), p => p.Id == "telefonos");
        var page = Assert.Single(SettingsPages.Build(new SettingsState { Phones = _pairing.View() }), p => p.Id == "telefonos");
        Assert.Null(page.Tab); // solo en la Console: el código no sale en los ajustes rápidos
    }

    [Fact]
    public async Task LaConsoleRecibeTodoLoQueSeMuestra()
    {
        _fake.Replies["phones.list"] = Phones(("t1", Now));
        await _pairing.RefreshAsync();
        await _pairing.ShowAsync();
        foreach (var arrived in new[] { false, true })
        {
            if (arrived) Arrives();
            var sent = _pairing.View();
            var line = ConsoleLink.Encode(new ConsoleMessage { Type = ConsoleLink.State, Pages = SettingsPages.Build(new SettingsState { Phones = sent }) });
            var got = ConsoleLink.Decode(line)!.Pages!.Single(p => p.Id == "telefonos").Rows.Single(r => r.Kind == RowKind.Phones).Phones!;
            Assert.Equal(JsonSerializer.Serialize(sent), JsonSerializer.Serialize(got));
        }
    }
}

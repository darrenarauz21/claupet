using System.Text.Json;

namespace Claupet.Tests;

/// <summary>Lo que un teléfono vinculado ve y puede hacer: solo las sesiones abiertas en Claupet Terminal y sus permisos.</summary>
public sealed class PhoneBridgeTests
{
    const string Session = "0d5c6f0e-1111-4222-8333-944445555666";

    static readonly OpenSession Open = new("pestaña", Session, "Impuesto", PhoneStatus.Waiting);

    readonly List<(PendingApproval Item, PhoneChoice Choice, string? Reason, string Phone)> _answered = [];
    readonly List<string> _closed = [];
    readonly PhoneBridge _bridge;

    public PhoneBridgeTests()
    {
        _bridge = new PhoneBridge((item, choice, reason, phone) => _answered.Add((item, choice, reason, phone)), _closed.Add);
        _bridge.SetSessions([Open]);
    }

    static PendingApproval Permission(string session = Session, bool terminal = true, bool question = false, string tool = "Bash", string input = """{"command":"cargo test"}""") =>
        new(new ApprovalRequest(session, @"C:\repo", tool, "cargo test", input,
            question ? [new AskedQuestion("¿Cuál?", [("A", ""), ("B", "")], false)] : null) { FromTerminal = terminal }, "Impuesto");

    static JsonElement Json(string text)
    {
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.Clone();
    }

    static JsonElement Reply(string id, string choice) => Json($$"""{"type":"answer_permission","permission":"{{id}}","choice":{{choice}}}""");

    static JsonElement Close(string key) => Json($$"""{"type":"close_session","session":"{{key}}"}""");

    List<string> Shown() => [.. _bridge.State()["permissions"]!.AsArray().Select(p => (string)p!["id"]!)];

    [Fact]
    public void ElEstadoLlevaLasSesionesYSusPermisos()
    {
        var item = Permission();
        _bridge.SetPending([item]);

        Assert.Equal($$"""{"sessions":[{"id":"s","title":"Impuesto","status":"waiting"}],"permissions":[{"id":"{{item.Id}}","session":"s","text":"cargo test","expires":null}]}""",
            _bridge.State().ToJsonString().Replace("pesta\\u00F1a", "s"));
    }

    [Fact]
    public async Task SoloSeVeYSeContestaLoQueClaupetTerminalEspera()
    {
        var detached = Permission();
        detached.Detached = true;
        PendingApproval[] others = [Permission(session: "otra"), Permission(terminal: false), Permission(question: true), detached];
        _bridge.SetPending(others);

        Assert.Empty(Shown());
        foreach (var item in others) Assert.Equal(PhoneReply.TooLate, await _bridge.Handle("t1", Reply(item.Id, """{"type":"allow_once"}""")));
        Assert.Empty(_answered);
    }

    [Fact]
    public async Task ContestaElPermisoQueSePidióYNoElQueLlegóDespués()
    {
        var first = Permission();
        var second = Permission();
        _bridge.SetPending([first, second]);

        Assert.Equal(PhoneReply.Done, await _bridge.Handle("t1", Reply(second.Id, """{"type":"deny","reason":"Mejor sin red"}""")));
        Assert.Equal((second, PhoneChoice.Deny, "Mejor sin red", "t1"), Assert.Single(_answered));

        // Se contestó en el equipo mientras el teléfono decidía.
        _bridge.SetPending([second]);
        Assert.Equal(PhoneReply.TooLate, await _bridge.Handle("t1", Reply(first.Id, """{"type":"allow_once"}""")));
        Assert.Single(_answered);
    }

    [Fact]
    public async Task LoQueNoConoceNoPermiteNada()
    {
        var item = Permission();
        _bridge.SetPending([item]);

        foreach (var request in new[] { Reply(item.Id, """{"type":"allow_forever"}"""), Reply(item.Id, "true"), Json("""{"type":"answer_permission"}"""), Json("""{"type":"send_message"}"""), Json("7") })
            Assert.Equal(PhoneReply.NotSupported, await _bridge.Handle("t1", request));
        Assert.Empty(_answered);
    }

    [Fact]
    public async Task CerrarEsperaAQueLaConsoleCierreYSePideUnaVez()
    {
        var first = _bridge.Handle("t1", Close(Open.Key));
        var second = _bridge.Handle("t2", Close(Open.Key));
        Assert.False(first.IsCompleted);
        Assert.Equal([Open.Key], _closed);

        _bridge.SetSessions([]);
        _bridge.Closed(Open.Key);

        Assert.Equal(PhoneReply.Done, await first.WaitAsync(Espera.Tope));
        Assert.Equal(PhoneReply.Done, await second.WaitAsync(Espera.Tope));
        Assert.Equal(PhoneReply.AlreadyClosed, await _bridge.Handle("t1", Close(Open.Key)));
        Assert.Equal([Open.Key], _closed);
    }

    [Theory]
    [InlineData("Bash", """{"command":"rm -rf x","description":"Limpia"}""", "rm -rf x")]
    [InlineData("Edit", """{"file_path":"C:/repo/a.cs","old_string":"a"}""", "Edit\nC:/repo/a.cs")]
    [InlineData("mcp__db__run", """{"sql":"delete from t","limit":5}""", "mcp__db__run\n{\"sql\":\"delete from t\",\"limit\":5}")]
    [InlineData("Grep", "[]", "Grep\n[]")]
    public void ElTextoDiceQuéSeVaAPermitir(string tool, string input, string text) =>
        Assert.Equal(text, PhoneBridge.Text(Permission(tool: tool, input: input).Request));

    [Fact]
    public void LasSesionesVanDeLaConsoleALaBandeja()
    {
        var sent = new ConsoleMessage { Type = ConsoleLink.PhoneSessions, Sessions = [Open, new("b", null, "Nueva", PhoneStatus.Ready)] };
        var received = ConsoleLink.Decode(ConsoleLink.Encode(sent))!;

        Assert.Equal(sent.Sessions, received.Sessions);
        // Una bandeja de antes no lo manda: no hay teléfonos.
        Assert.False(ConsoleLink.Decode("""{"Type":"estado"}""")!.Phone);
    }

    [Fact]
    public void ElMotivoLlegaAlAgente()
    {
        Assert.Contains("Mejor sin red", Approvals.Deny(" Mejor sin red "));
        Assert.Equal(Approvals.Deny(), Approvals.Deny("  "));
    }
}

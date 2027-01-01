using System.Text.Json;
using Claupet;

namespace Claupet.Tests;

/// <summary>
/// Las alertas de los agentes: la herramienta alert_send y «cpt alert», el texto limpio y corto, las repetidas que se
/// juntan, el límite por sesión, las que se guardan y lo que se avisa.
/// </summary>
public sealed class AlertasTests : IDisposable
{
    static readonly DateTimeOffset Now = new(2026, 12, 31, 15, 0, 0, TimeSpan.FromHours(-5));
    const string Session = "0123456789abcdef";

    readonly TempDir _dir = new();
    string File => _dir["alertas.json"];

    public void Dispose() => _dir.Dispose();

    (AlertOutcome Outcome, AlertEntry Alert) Send(string title, string message = "", string level = AlertLevels.Info, string? key = null, bool resolved = false, double at = 0, string? session = Session) =>
        Alerts.Send(new AlertDraft(title, message, level, key, resolved), new AlertSender(session, _dir.Path, "Codex"), Now.AddMinutes(at), File);

    /// <summary>Lo que hace la bandeja: las que hay y las que toca avisar.</summary>
    (IReadOnlyList<AlertEntry> All, IReadOnlyList<AlertEntry> New) Take(double at = 0, int keep = 100, int days = 30) => Alerts.Take(_ => { }, keep, days, Now.AddMinutes(at), File);

    static JsonElement Args(object value) => JsonSerializer.SerializeToElement(value);

    // ── El texto ────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("  Puerto \t 22\r\nabierto ", "Puerto 22 abierto")]
    [InlineData("todo \u202Egpj.exe\u202C bien", "todo gpj.exe bien")] // texto al revés
    [InlineData("pa\u200Bga\uFEFFdo", "pagado")] // invisibles
    [InlineData("a\u001b[31mrojo\u0007", "a[31mrojo")]
    [InlineData("\uD800suelto", "suelto")]
    [InlineData("\u0000\u200B \n", "")]
    public void ElTextoQuedaPlanoYSinNadaEscondido(string text, string clean) => Assert.Equal(clean, Alerts.Clean(text, 80));

    [Fact]
    public void ElTextoSeCortaSinPartirUnCaracter()
    {
        Assert.Equal("aaaa…", Alerts.Clean(new string('a', 9), 4));
        Assert.Equal("aaa\U0001F6A8…", Alerts.Clean("aaa\U0001F6A8\U0001F6A8", 4));
        Assert.Equal("aaaa", Alerts.Clean("aaaa  ", 4));
        Assert.Equal("uno\ndos tres", Alerts.Clean("uno \n\n dos\ttres\n", 80, lines: true));
        var alert = Send(new string('t', 5000), new string('m', 100_000)).Alert;
        Assert.Equal((Alerts.MaxTitle + 1, Alerts.MaxMessage + 1), (alert.Title.Length, alert.Message.Length));
    }

    // ── La herramienta ──────────────────────────────────────────────────────────────────────

    [Fact]
    public void UnAgenteMandaUnaAlertaYLaDaPorResueltaConSuClave()
    {
        var reply = AlertTools.Run("alert_send", Args(new { title = "Equipo nuevo en la red", message = "192.0.2.7 pide puertos", level = "urgent", key = "escaneo" }), Session, _dir.Path, "Gemini CLI", Now, File);
        Assert.Contains("escaneo", reply);
        var alert = Assert.Single(Take().New);
        Assert.Equal(("Equipo nuevo en la red", "192.0.2.7 pide puertos", "urgent", Session, "Gemini CLI"), (alert.Title, alert.Message, alert.Level, alert.Session, alert.AgentName));
        Assert.Empty(Take().New); // ya se avisó

        AlertTools.Run("alert_send", Args(new { key = "escaneo", resolved = true, message = "Era la impresora" }), Session, _dir.Path, "Gemini CLI", Now.AddMinutes(1), File);
        var (all, fresh) = Take();
        Assert.Empty(fresh);
        Assert.Equal((true, "Era la impresora", "192.0.2.7 pide puertos"), (all.Single().Resolved, all.Single().Outcome, all.Single().Message));
    }

    [Fact]
    public void LoQueFaltaONoSeEntiendeVuelveComoErrorParaElModelo()
    {
        string Error(object args) => Assert.Throws<CanvasException>(() => AlertTools.Run("alert_send", Args(args), Session, _dir.Path, "Codex", Now, File)).Message;
        Assert.Contains("title", Error(new { message = "sin título" }));
        Assert.Contains("title", Error(new { title = "\u200B" }));
        Assert.Contains("level", Error(new { title = "x", level = "critical" }));
        Assert.Contains("key", Error(new { resolved = true }));
        Assert.Contains("no alert", Error(new { resolved = true, key = "otra" }));
        Assert.Empty(Take().All);
    }

    [Fact]
    public void LlegaATodosLosAgentesSinPreguntarYPorElServidorMcp()
    {
        Assert.Contains("alert_send", CanvasMcp.SafeTools);
        var server = new CanvasMcp.Server(new CanvasStore(_dir["canvas"]), "OpenCode", _dir.Path, Session);
        var title = "Alerta " + Guid.NewGuid().ToString("N")[..8];
        var reply = server.Handle(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name = "alert_send", arguments = new { title } } }))!;
        Assert.Contains(title, reply);
        var saved = Alerts.Take(_ => { }, 100, 30, DateTimeOffset.Now).All.Single(a => a.Title == title);
        Assert.Equal((Session, "OpenCode"), (saved.Session, saved.AgentName));
    }

    // ── Las repetidas ───────────────────────────────────────────────────────────────────────

    [Fact]
    public void LaMismaAlertaSeCuentaSinVolverAAvisar()
    {
        Send("Caído", "El sitio no responde");
        Take();
        for (var i = 1; i <= 20; i++) Assert.Equal(AlertOutcome.Updated, Send("Caído", "El sitio no responde", at: i).Outcome);
        var (all, fresh) = Take(20);
        Assert.Empty(fresh);
        Assert.Equal(21, all.Single().Times);
    }

    [Fact]
    public void ConLaMismaClaveVuelveAAvisarSoloSiSeAgravaSiVuelveOSiCambioHaceRato()
    {
        Send("Disco al 80 %", key: "disco");
        Take();
        Assert.Equal(AlertOutcome.Updated, Send("Disco al 81 %", key: "disco", at: 1).Outcome);
        Assert.Equal(AlertOutcome.Sent, Send("Disco al 95 %", level: AlertLevels.Warning, key: "disco", at: 2).Outcome); // se agravó
        Assert.Equal(AlertOutcome.Sent, Send("Disco al 96 %", level: AlertLevels.Warning, key: "disco", at: 8).Outcome); // cambió y pasó el rato
        Assert.Equal(AlertOutcome.Resolved, Send("", key: "disco", resolved: true, at: 9).Outcome);
        Assert.Equal(AlertOutcome.Sent, Send("Disco al 90 %", key: "disco", at: 9.5).Outcome); // volvió
        var alert = Take(10).New.Single();
        Assert.Equal((4, "Disco al 90 %", false, 5), (alert.News, alert.Title, alert.Resolved, alert.Times));
    }

    [Fact]
    public void UnaMasLeveNoTapaLaUrgenteQueNadieHaVisto()
    {
        var urgent = Send("Intrusión", "Alguien entró", AlertLevels.Urgent, "red").Alert;
        Take();
        Assert.Equal(AlertOutcome.Kept, Send("Todo en orden", "Nada que ver", AlertLevels.Info, "red", at: 30).Outcome);
        Assert.Equal(("Intrusión", "urgent", 2), (Take(30).All.Single().Title, Take(30).All.Single().Level, Take(30).All.Single().Times));
        Assert.True(Alerts.See(urgent.Id, 1, File));
        Assert.Equal(AlertOutcome.Sent, Send("Todo en orden", "Nada que ver", AlertLevels.Info, "red", at: 31).Outcome); // ya la vio
    }

    [Fact]
    public void VerUnaNoCuentaSiHuboOtraNovedadDespues()
    {
        var alert = Send("Calor", key: "t").Alert;
        Send("Mucho calor", level: AlertLevels.Urgent, key: "t", at: 1);
        Assert.False(Alerts.See(alert.Id, 1, File));
        Assert.False(Alerts.See("no-existe", 1, File));
        Assert.True(Alerts.See(alert.Id, 2, File));
        Assert.True(Take().All.Single().Seen);
    }

    // ── El límite ───────────────────────────────────────────────────────────────────────────

    [Fact]
    public void UnaSesionQueMandaMuchasSeFrenaYLaPrimeraUrgenteSaleIgual()
    {
        for (var i = 0; i < 50; i++) Assert.Equal(i < Alerts.MaxPerWindow ? AlertOutcome.Sent : AlertOutcome.Limited, Send($"Ruido {i}").Outcome);
        Assert.Equal(Alerts.MaxPerWindow, Take().All.Count);
        Assert.Equal(46, Take().All.Max(a => a.Times)); // las demás se contaron

        for (var i = 0; i < 50; i++) Assert.Equal(i < Alerts.MaxPerWindow ? AlertOutcome.Sent : AlertOutcome.Limited, Send($"Urgente {i}", level: AlertLevels.Urgent, at: 1).Outcome);
        var all = Take().All;
        Assert.Equal(2 * Alerts.MaxPerWindow, all.Count);
        Assert.Contains(all, a => a.Title == "Urgente 0");
        Assert.All(all.Take(Alerts.MaxPerWindow), a => Assert.Equal(AlertLevels.Urgent, a.Level)); // las urgentes sin ver, delante

        Assert.Equal(AlertOutcome.Sent, Send("De otra sesión", session: "fedcba", at: 1).Outcome);
        Assert.Equal(AlertOutcome.Sent, Send("Más tarde", at: 11).Outcome);
    }

    [Fact]
    public void CambiarDeClaveOAgravarUnaYOtraVezTampocoPasaElLimite()
    {
        for (var i = 0; i < 40; i++)
        {
            Send($"Sube {i}", level: AlertLevels.Urgent, key: "k", at: i * 0.1);
            Send("", key: "k", resolved: true, at: i * 0.1);
        }
        Assert.Equal(Alerts.MaxPerWindow, Take().All.Single().News);
    }

    // ── Lo que se guarda ────────────────────────────────────────────────────────────────────

    [Fact]
    public void SeGuardanHastaElTopeYLosDiasDeLosAjustesYLasUrgentesSinVerDeUltimas()
    {
        Send("Urgente vieja", level: AlertLevels.Urgent);
        for (var i = 1; i <= 12; i++) Send($"Aviso {i}", at: i * 20);
        var all = Take(300, keep: 4).All;
        Assert.Equal(["Urgente vieja", "Aviso 12", "Aviso 11", "Aviso 10"], all.Select(a => a.Title));
        Assert.Empty(Take(60 * 24 * 31).All);
    }

    [Fact]
    public void LasQueLlegaronConClaupetCerradoSeAvisanAlAbrirlo()
    {
        Send("Primera");
        Send("Segunda", at: 1);
        Assert.Equal(["Primera", "Segunda"], Take(600).New.Select(a => a.Title));
    }

    [Fact]
    public void UnArchivoDanadoEmpiezaDeNuevoEnVezDePerderLaAlerta()
    {
        _dir.Write("alertas.json", "{\"alerts\":[{");
        Assert.Equal(AlertOutcome.Sent, Send("Sigue saliendo").Outcome);
        Assert.Single(Take().New);
    }

    [Fact]
    public void VariasSesionesALaVezNoSePisan()
    {
        Parallel.For(0, 12, i => Send($"De {i}", session: $"abc{i:x}"));
        Assert.Equal(12, Take().All.Count);
    }

    // ── cpt alert ───────────────────────────────────────────────────────────────────────────

    [Fact]
    public void UnScriptAvisaConCptYLaDaPorResuelta()
    {
        var key = "k" + Guid.NewGuid().ToString("N")[..8];
        int Cpt(params string[] args) => CptCli.Run([.. args, "--lang", "es"], TextWriter.Null, TextWriter.Null, _dir.Path);
        AlertEntry Saved() => Alerts.Take(_ => { }, 100, 30, DateTimeOffset.Now).All.Single(a => a.Key == key);

        Assert.Equal(0, Cpt("alert", "Puerto abierto", "El", "22", "--level", "urgent", "--key", key));
        Assert.Equal(("Puerto abierto", "El 22", "urgent", _dir.Path), (Saved().Title, Saved().Message, Saved().Level, Saved().Folder));
        Assert.Equal(0, Cpt("alerta", "--key", key, "--resolved", "Se cerró"));
        Assert.Equal((true, "Se cerró"), (Saved().Resolved, Saved().Outcome));

        Assert.Equal(2, Cpt("alert"));
        Assert.Equal(2, Cpt("alert", "x", "--level", "mucho"));
        Assert.Equal(2, Cpt("alert", "x", "--key"));
        Assert.Equal(2, Cpt("alert", "--resolved"));
        Assert.Equal(1, Cpt("alert", "--key", "no-existe", "--resolved"));
    }
}

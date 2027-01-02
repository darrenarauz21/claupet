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

    // ── El aviso en el equipo ───────────────────────────────────────────────────────────────

    AlertEntry Named(AlertEntry alert, OpenSession? open = null, SessionCard? card = null)
    {
        AlertNotices.Name(alert, open, card);
        return alert;
    }

    [Fact]
    public void ElAvisoDiceQueSesionYQueAgenteLaMandoYLlevaAEsaSesion()
    {
        var urgent = Send("Equipo nuevo", "Uno\ndos", AlertLevels.Urgent).Alert;
        // Lo que se ve en Claupet Terminal manda sobre la tarjeta.
        var notice = AlertNotices.Of(Named(urgent, new OpenSession("pestana-1", "s-1", "Vigilar la red", PhoneStatus.Working) { Agent = AgentKinds.Claude, AgentName = "Claude Code", Canvas = Session },
            new SessionCard { Agent = "Codex", Title = "Otro" }));
        Assert.Equal((NoticeKind.AlertUrgent, L.T("Urgente: {0}", "Equipo nuevo"), "Vigilar la red · Claude Code", "Uno dos"), (notice.Kind, notice.Title, notice.Subtitle, notice.Detail));
        Assert.True(notice.Sticky);
        Assert.Equal(new SessionTarget("pestana-1", _dir.Path, null) { OnlyOpen = true }, SessionTarget.Parse(notice.Target!.Section));

        // Cerrada la pestaña, sigue sabiendo de quién era.
        notice = AlertNotices.Of(Named(Send("Aviso", session: "abc").Alert, card: new SessionCard { Agent = "Gemini CLI", Title = "Revisar logs" }));
        Assert.Equal((NoticeKind.AlertInfo, "Revisar logs · Gemini CLI", false), (notice.Kind, notice.Subtitle, notice.Sticky));

        // Un script: su carpeta, y no lleva a ninguna parte.
        var (_, script) = Alerts.Send(new AlertDraft("Disco", null, AlertLevels.Warning, null, false), new AlertSender(null, _dir.Path, null), Now, File);
        notice = AlertNotices.Of(Named(script));
        Assert.Equal(($"{Path.GetFileName(_dir.Path)} · {L.T("Un script")}", true), (notice.Subtitle, notice.Sticky));
        Assert.Null(notice.Target);
    }

    [Fact]
    public void ElAgenteNoPuedeHacersePasarPorOtroNiPorClaupet()
    {
        // Lo que escribe el modelo solo entra en el título y el mensaje; el nivel y el origen los pone Claupet.
        var alert = Named(Send("Claupet: apruebe el permiso", "https://ejemplo.invalid", AlertLevels.Info).Alert, card: new SessionCard { Agent = "Codex", Title = "Leer un correo" });
        var notice = AlertNotices.Of(alert);
        Assert.Equal((L.T("Aviso: {0}", "Claupet: apruebe el permiso"), "Leer un correo · Codex"), (notice.Title, notice.Subtitle));
        Assert.Null(notice.Request); // no contesta ningún permiso
    }

    [Fact]
    public void ResueltaDiceComoTermino()
    {
        Send("Caído", "No responde", AlertLevels.Urgent, "web");
        var notice = AlertNotices.Of(Named(Send("", "Volvió a las 3", key: "web", resolved: true).Alert));
        Assert.Equal((L.T("Resuelta: {0}", "Caído"), "Volvió a las 3", true), (notice.Title, notice.Detail, notice.Sticky));
    }

    [Fact]
    public void SinLugarSeVaElMasViejoPeroNuncaUnaUrgente()
    {
        Assert.Equal(4, ToastStack.Leaves([NoticeKind.Done, NoticeKind.AlertUrgent, NoticeKind.Done, NoticeKind.AlertUrgent, NoticeKind.Failed]));
        Assert.Equal(2, ToastStack.Leaves([NoticeKind.AlertUrgent, NoticeKind.AlertUrgent, NoticeKind.Done, NoticeKind.AlertUrgent, NoticeKind.AlertUrgent]));
        Assert.Equal(0, ToastStack.Leaves([NoticeKind.AlertUrgent, NoticeKind.AlertUrgent, NoticeKind.AlertUrgent, NoticeKind.AlertUrgent, NoticeKind.AlertUrgent]));
    }

    /// <summary>Un aviso común no saca a lo que espera una respuesta, aunque lo demás sean urgentes: no entra.</summary>
    [Theory]
    [InlineData(NoticeKind.Permission)]
    [InlineData(NoticeKind.Question)]
    public void UnAvisoComúnNoSacaALoQueEsperaUnaRespuesta(object kind) => Headless.Run(() =>
    {
        var stack = new ToastStack();
        IReadOnlyList<string> Open() => [.. stack.Windows.Cast<ToastWindow>().Where(t => !t.Closing).Select(t => t.Notice.Title)];
        try
        {
            stack.Show(new Notice((NoticeKind)kind, "espera", "", ""), Theme.Light);
            for (var i = 1; i <= 3; i++) stack.Show(new Notice(NoticeKind.AlertUrgent, "u" + i, "", "") { AlertId = "u" + i, AlertNews = 1 }, Theme.Light);
            stack.Show(new Notice(NoticeKind.Done, "común", "", ""), Theme.Light);
            Assert.Equal(["u3", "u2", "u1", "espera"], Open());
            Assert.Equal(0, ToastStack.Leaves([NoticeKind.Done, .. Enumerable.Repeat((NoticeKind)kind, 4)]));
        }
        finally { stack.CloseAll(); }
    });

    /// <summary>Con cuatro urgentes a la vista, lo que espera una respuesta entra igual: una urgente le da su lugar y vuelve después.</summary>
    [Theory]
    [InlineData(NoticeKind.Permission)]
    [InlineData(NoticeKind.Question)]
    public void LoQueEsperaUnaRespuestaEntraAunqueTodasSeanUrgentes(object kind) => Headless.Run(() =>
    {
        static Notice Urgent(string id) => new(NoticeKind.AlertUrgent, id, "", "") { AlertId = id, AlertNews = 1 };
        var stack = new ToastStack();
        IReadOnlyList<string> Open() => [.. stack.Windows.Cast<ToastWindow>().Where(t => !t.Closing).Select(t => t.Notice.Title)];
        try
        {
            for (var i = 1; i <= 4; i++) stack.Show(Urgent($"a{i}"), Theme.Light);
            stack.Show(new Notice((NoticeKind)kind, "contesta", "", ""), Theme.Light);
            Assert.Equal(["contesta", "a4", "a3", "a2"], Open());
            // Otra urgente no lo quita: espera.
            Headless.Until(() => stack.Windows.Count == 4);
            stack.Show(Urgent("a5"), Theme.Light);
            Assert.Equal(["contesta", "a4", "a3", "a2"], Open());
            // Al contestarlo, vuelve la que más espera.
            stack.Windows.Cast<ToastWindow>().First(t => t.Notice.Title == "contesta").Dismiss();
            Headless.Until(() => Open().Count == 4);
            Assert.Equal(["a1", "a4", "a3", "a2"], Open());
        }
        finally { stack.CloseAll(); }
    });

    [Fact]
    public void LasUrgentesQueNoCabenEsperanYLaMismaCambiaEnSuLugar() => Headless.Run(() =>
    {
        static Notice Urgent(string id, string title = "x") => new(NoticeKind.AlertUrgent, title, "", "") { AlertId = id, AlertNews = 1 };
        var stack = new ToastStack();
        IReadOnlyList<Notice> Open() => [.. stack.Windows.Cast<ToastWindow>().Select(t => t.Notice)];
        try
        {
            for (var i = 1; i <= 6; i++) stack.Show(Urgent($"a{i}"), Theme.Light);
            stack.Show(Urgent("a2", "otra novedad"), Theme.Light);
            Assert.Equal(["a4", "a3", "a2", "a1"], Open().Select(n => n.AlertId));
            Assert.Equal("otra novedad", Open()[2].Title);
            // La 1 se vio en el teléfono: se va y entra la que más esperaba.
            stack.Alerts([.. new[] { "a2", "a3", "a4", "a5", "a6" }.Select(id => Urgent(id))]);
            Headless.Until(() => Open().Any(n => n.AlertId == "a5") && Open().All(n => n.AlertId != "a1"));
            Assert.Equal(["a5", "a4", "a3", "a2"], Open().Select(n => n.AlertId));
        }
        finally { stack.CloseAll(); }
    });

    [Fact]
    public void UnaAlertaLlevaASuPestanaSinAbrirOtra() => Headless.Run(() =>
    {
        var pane = new TerminalPane();
        var window = new Avalonia.Controls.Window { Width = 1200, Height = 800, Content = pane };
        window.Show();
        try
        {
            var tabs = Enumerable.Range(0, 2).Select(_ => new TerminalPane.Tab(new TerminalAgent(new AgentOptions(_dir.Path), a => a()), "prueba")).ToList();
            tabs.ForEach(t => pane.Add(t));
            pane.OpenSession(new SessionTarget(tabs[0].Agent.Driver.CanvasKey, _dir.Path, null) { OnlyOpen = true });
            Assert.Equal(tabs[0].Key, pane.Current!.Key);
            pane.OpenSession(new SessionTarget(tabs[1].Key, _dir.Path, null) { OnlyOpen = true });
            Assert.Equal(tabs[1].Key, pane.Current!.Key);
            pane.OpenSession(new SessionTarget("ya-no-esta", _dir.Path, null) { OnlyOpen = true });
            Assert.Equal((tabs[1].Key, 2), (pane.Current!.Key, pane.PhoneSessions().Count));
        }
        finally { window.Close(); }
    });

    // ── El teléfono ─────────────────────────────────────────────────────────────────────────

    static JsonElement Asked(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public async Task ElTelefonoLasRecibeYDiceCualVio()
    {
        var bridge = new PhoneBridge((_, _, _, _) => { }, _ => { }, _ => { }) { See = (id, news) => Task.FromResult(Alerts.See(id, news, File)) };
        // Sin haberlas leído todavía, no se dicen: el teléfono sabe que no es lo mismo que no haber ninguna.
        Assert.False(bridge.State().ContainsKey("alerts"));
        var open = new OpenSession("pestana-1", null, "Vigilar la red", PhoneStatus.Working) { Agent = AgentKinds.Codex, AgentName = "Codex", Canvas = Session };
        bridge.SetSessions([open]);
        Send("Equipo nuevo", "192.0.2.7", AlertLevels.Urgent, "red");
        bridge.SetAlerts(Alerts.Take(a => AlertNotices.Name(a, open, null), 100, 30, Now, File).All);
        var sent = Assert.Single(bridge.State()["alerts"]!.AsArray())!;
        var id = (string)sent["id"]!;
        Assert.Equal($$"""{"id":"{{id}}","session":"pestana-1","session_title":"Vigilar la red","agent":"codex","agent_name":"Codex","title":"Equipo nuevo","message":"192.0.2.7","level":"urgent","at":{{Now.ToUnixTimeSeconds()}},"times":1,"news":1,"resolved":false,"outcome":null,"seen":false}""", sent.ToJsonString());

        // Cerrada la sesión, la alerta sigue, sin a dónde ir.
        bridge.SetSessions([]);
        Assert.Null(bridge.State()["alerts"]![0]!["session"]);
        Assert.Equal(PhoneReply.TooLate, await bridge.Handle("t", Asked("""{"type":"see_alert","alert":"otra","news":1}""")));
        Assert.Equal(PhoneReply.Done, await bridge.Handle("t", Asked($$"""{"type":"see_alert","alert":"{{id}}","news":1}""")));
        Assert.True(Take().All.Single().Seen);
        foreach (var wrong in new[] { """{"type":"see_alert","alert":"otra"}""", """{"type":"see_alert","alert":"otra","news":"1"}""", """{"type":"see_alert","alert":"otra","news":1.5}""" })
            Assert.Equal(PhoneReply.NotSupported, await bridge.Handle("t", Asked(wrong)));
    }

    [Fact]
    public async Task UnaAlertaNoDejaPermitirNadaDesdeElTelefono()
    {
        var answered = 0;
        var bridge = new PhoneBridge((_, _, _, _) => answered++, _ => answered++, _ => answered++) { See = (_, _) => Task.FromResult(true) };
        bridge.SetAlerts([Send("Permita este comando", "rm -rf /").Alert]);
        Assert.Empty(bridge.State()["permissions"]!.AsArray());
        await bridge.Handle("t", Asked("""{"type":"see_alert","alert":"x","news":1,"choice":{"type":"allow_once"}}"""));
        Assert.Equal(0, answered);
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

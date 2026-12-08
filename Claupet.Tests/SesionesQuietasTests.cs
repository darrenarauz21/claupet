namespace Claupet.Tests;

/// <summary>
/// Las sesiones quietas y el límite de uso (Ajustes › Terminal): cuándo se pausa sola una pestaña, cuándo se le pide que
/// siga después del límite y cómo se reconoce en lo que manda Claude Code que un turno se cortó por el límite. El reloj
/// siempre es uno fijo.
/// </summary>
public sealed class SesionesQuietasTests
{
    static readonly DateTimeOffset Now = new(2026, 12, 7, 15, 0, 0, TimeSpan.Zero);
    static readonly TimeSpan HalfHour = TimeSpan.FromMinutes(30);

    /// <summary>Una pestaña que se puede pausar: quieta desde hace 31 minutos y sin nada pendiente.</summary>
    static IdleTab Quiet(DateTimeOffset? since = null) => new(Resumable: true, Running: true, Busy: false, AwaitingAnswer: false,
        Visible: false, BackgroundTasks: 0, SpecialistsRunning: false, MessagesWaiting: false, QuietSince: since ?? Now.AddMinutes(-31));

    [Fact]
    public void SePausaLaQuietaPasadoElTiempo()
    {
        Assert.True(SessionHibernation.Due(Quiet(), Now, HalfHour));
        Assert.True(SessionHibernation.Due(Quiet(Now - HalfHour), Now, HalfHour));
    }

    [Fact]
    public void NoSePausaAntesDelTiempo() =>
        Assert.False(SessionHibernation.Due(Quiet(Now.AddMinutes(-29)), Now, HalfHour));

    [Fact]
    public void NoSePausaSiAlgoLaRetiene()
    {
        var quiet = Quiet();
        Assert.False(SessionHibernation.Due(quiet with { Resumable = false }, Now, HalfHour));      // no se podría retomar
        Assert.False(SessionHibernation.Due(quiet with { Running = false }, Now, HalfHour));        // ya no corre
        Assert.False(SessionHibernation.Due(quiet with { Busy = true }, Now, HalfHour));            // trabaja
        Assert.False(SessionHibernation.Due(quiet with { AwaitingAnswer = true }, Now, HalfHour));  // espera un permiso o una pregunta
        Assert.False(SessionHibernation.Due(quiet with { Visible = true }, Now, HalfHour));         // se ve
        Assert.False(SessionHibernation.Due(quiet with { BackgroundTasks = 1 }, Now, HalfHour));    // dejó algo en segundo plano
        Assert.False(SessionHibernation.Due(quiet with { SpecialistsRunning = true }, Now, HalfHour));
        Assert.False(SessionHibernation.Due(quiet with { MessagesWaiting = true }, Now, HalfHour));
        Assert.False(SessionHibernation.Due(quiet with { Scheduled = true }, Now, HalfHour));       // dejó algo programado
    }

    /// <summary>Una conversación con un turno por cada lista de herramientas (cada una, un paso que terminó bien).</summary>
    static AgentTranscript Turns(params string[][] turns)
    {
        var t = new AgentTranscript();
        t.Apply("""{"type":"system","subtype":"init","cwd":"C:\\proyecto","session_id":"s-1","model":"claude-haiku-5-5","permissionMode":"default"}""");
        var n = 0;
        foreach (var tools in turns)
        {
            t.Ask("Hazlo");
            foreach (var tool in tools)
            {
                n++;
                t.Apply("""{"type":"assistant","message":{"id":"m@N","model":"claude-haiku-5-5","content":[{"type":"tool_use","id":"tu@N","name":"@T","input":{}}]}}"""
                    .Replace("@N", n.ToString()).Replace("@T", tool));
                t.Apply("""{"type":"user","message":{"content":[{"type":"tool_result","tool_use_id":"tu@N","content":"ok"}]}}""".Replace("@N", n.ToString()));
            }
            t.Apply("""{"type":"result","subtype":"success","is_error":false,"duration_ms":10,"num_turns":1,"total_cost_usd":0,"result":"Listo."}""");
        }
        return t;
    }

    [Fact]
    public void LoProgramadoEnLaSesionLaRetiene()
    {
        Assert.False(SessionHibernation.Scheduled(Turns(["Read", "Bash"]).Blocks));
        // /loop con intervalo fijo: una tarea programada que sigue viva hasta borrarla.
        Assert.True(SessionHibernation.Scheduled(Turns(["CronCreate"], ["Read"]).Blocks));
        Assert.False(SessionHibernation.Scheduled(Turns(["CronCreate"], ["CronDelete"]).Blocks));
        // Un monitor sigue mirando hasta detenerlo.
        Assert.True(SessionHibernation.Scheduled(Turns(["Monitor"]).Blocks));
        Assert.False(SessionHibernation.Scheduled(Turns(["Monitor"], ["TaskStop"]).Blocks));
        // /loop sin intervalo: el último turno pidió despertarse; si un turno después ya no lo pidió, el ciclo terminó.
        Assert.True(SessionHibernation.Scheduled(Turns(["Read"], ["ScheduleWakeup"]).Blocks));
        Assert.False(SessionHibernation.Scheduled(Turns(["ScheduleWakeup"], ["Read"]).Blocks));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(30, 30)]
    [InlineData(5000, 1440)]
    public void LaEsperaQuedaEntreUnMinutoYUnDia(int minutes, int expected) =>
        Assert.Equal(expected, SessionHibernation.Clamp(minutes));

    [Fact]
    public void LasEsperasQueSeOfrecenEstanEnElRango() =>
        Assert.All(SessionHibernation.Choices, m => Assert.Equal(m, SessionHibernation.Clamp(m)));

    [Fact]
    public void SeSigueUnMinutoDespuesDelReinicio()
    {
        var resets = Now.AddHours(2);
        Assert.Equal(resets + TimeSpan.FromMinutes(1), LimitResume.When(resets, Now));
        Assert.NotNull(LimitResume.When(Now.AddHours(23).AddMinutes(59), Now));
    }

    [Fact]
    public void NoSeProgramaSinHoraNiSiYaPasoNiSiFaltaUnDiaOMas()
    {
        Assert.Null(LimitResume.When(null, Now));
        Assert.Null(LimitResume.When(Now, Now));
        Assert.Null(LimitResume.When(Now.AddMinutes(-5), Now));
        Assert.Null(LimitResume.When(Now.AddHours(24), Now));
        Assert.Null(LimitResume.When(Now.AddDays(3), Now));
    }

    [Theory]
    [InlineData("Claude AI usage limit reached|1793470000", true)]
    [InlineData("You've hit your limit · resets 3pm", true)]
    [InlineData("Claude usage limit reached. Your limit will reset at 3pm.", true)]
    // Sin la hora después de la barra, «limit reached» no basta: lo reconoce el rechazo que manda Claude Code.
    [InlineData("5-hour limit reached ∙ resets 3pm", false)]
    [InlineData("Context limit reached · /compact or /clear to continue", false)]
    [InlineData("API Error: 429 rate limit exceeded, retrying", false)]
    [InlineData("Listo, ya cambié el archivo.", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void ReconoceElAvisoDeLimite(string? text, bool expected) =>
        Assert.Equal(expected, LimitResume.IsLimitText(text));

    [Fact]
    public void LeeLaHoraDelAvisoConBarra()
    {
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1793470000), LimitResume.ResetIn("Claude AI usage limit reached|1793470000"));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1793470000), LimitResume.ResetIn("Claude AI usage limit reached|1793470000000"));
        Assert.Null(LimitResume.ResetIn("You've hit your limit · resets 3pm"));
        Assert.Null(LimitResume.ResetIn("algo|sin número"));
        Assert.Null(LimitResume.ResetIn(null));
    }

    // ── Lo que manda Claude Code ───────────────────────────────────────────────────────────

    const long Resets = 1793470000;
    const long Weekly = 1793900000;

    static AgentTranscript Started()
    {
        var t = new AgentTranscript();
        t.Apply("""{"type":"system","subtype":"init","cwd":"C:\\proyecto","session_id":"s-1","model":"claude-haiku-5-5","permissionMode":"default"}""");
        t.Ask("Sigue con la tarea");
        return t;
    }

    /// <summary>Un rate_limit_event con las horas de ejemplo: @R, el reinicio de las 5 horas; @W, el de la semana.</summary>
    static string Limits(string line) => line.Replace("@R", Resets.ToString()).Replace("@W", Weekly.ToString());

    static string Synthetic(string text) =>
        $$"""{"type":"assistant","message":{"id":"m9","model":"<synthetic>","content":[{"type":"text","text":"{{text}}"}]},"error":"rate_limit"}""";

    static string Result(string text, bool failed) =>
        $$"""{"type":"result","subtype":"success","is_error":{{(failed ? "true" : "false")}},"duration_ms":120,"num_turns":1,"total_cost_usd":0,"result":"{{text}}"}""";

    [Fact]
    public void UnTurnoRechazadoPorElLimiteDiceCuandoSeReinicia()
    {
        var t = Started();
        t.Apply(Limits("""{"type":"rate_limit_event","rate_limit_info":{"status":"rejected","resetsAt":@R,"rateLimitType":"five_hour","unifiedWindows":{"five_hour":{"utilization":1.0,"resetsAt":@R,"status":"rejected"},"seven_day":{"utilization":0.63,"resetsAt":@W,"status":"allowed"}}}}"""));
        t.Apply(Synthetic("You've hit your limit · resets 3pm"));
        t.Apply(Result("You've hit your limit · resets 3pm", failed: true));

        Assert.True(t.LimitHit);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(Resets), t.LimitResetsAt);
        Assert.Equal(100.0, t.FiveHour);
        Assert.False(t.Busy);
    }

    [Fact]
    public void ElAvisoViejoTraeLaHoraEnElTexto()
    {
        var t = Started();
        t.Apply(Result($"Claude AI usage limit reached|{Resets}", failed: true));

        Assert.True(t.LimitHit);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(Resets), t.LimitResetsAt);
    }

    [Fact]
    public void SinHoraEnElAvisoUsaLaVentanaAgotada()
    {
        var t = Started();
        // Antes del corte, la semana ya estaba al 100 %: su reinicio es la hora de seguir.
        t.Apply(Limits("""{"type":"rate_limit_event","rate_limit_info":{"status":"allowed","unifiedWindows":{"five_hour":{"utilization":0.4,"resetsAt":@R,"status":"allowed"},"seven_day":{"utilization":1.0,"resetsAt":@W,"status":"allowed"}}}}"""));
        t.Apply(Synthetic("You've hit your limit"));
        t.Apply(Result("You've hit your limit", failed: false));

        Assert.True(t.LimitHit);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(Weekly), t.LimitResetsAt);
    }

    [Fact]
    public void ElLimiteSinHoraConocidaNoTraeHora()
    {
        var t = Started();
        t.Apply(Synthetic("You've hit your limit"));
        t.Apply(Result("You've hit your limit", failed: true));

        Assert.True(t.LimitHit);
        Assert.Null(t.LimitResetsAt);
    }

    [Fact]
    public void UnaRespuestaQueHablaDeLimitesNoEsUnCorte()
    {
        var t = Started();
        t.Apply("""{"type":"assistant","message":{"id":"m1","model":"claude-haiku-5-5","content":[{"type":"text","text":"El servidor responde usage limit reached cuando se pasa."}]}}""");
        t.Apply(Result("El servidor responde usage limit reached cuando se pasa.", failed: false));

        Assert.False(t.LimitHit);
        Assert.Null(t.LimitResetsAt);
    }

    [Fact]
    public void UnRechazoQueNoCortaElTurnoNoEsUnCorte()
    {
        // Con el uso extra de la cuenta, la ventana puede salir rechazada y el turno terminar bien.
        var t = Started();
        t.Apply(Limits("""{"type":"rate_limit_event","rate_limit_info":{"status":"rejected","resetsAt":@R,"unifiedWindows":{"five_hour":{"utilization":1.0,"resetsAt":@R,"status":"rejected"}}}}"""));
        t.Apply("""{"type":"assistant","message":{"id":"m1","model":"claude-haiku-5-5","content":[{"type":"text","text":"Hecho."}]}}""");
        t.Apply(Result("Hecho.", failed: false));

        Assert.False(t.LimitHit);
    }

    [Fact]
    public void UnPedidoNuevoOlvidaElLimiteAnterior()
    {
        var t = Started();
        t.Apply(Result($"Claude AI usage limit reached|{Resets}", failed: true));
        Assert.True(t.LimitHit);

        t.Ask(LimitResume.Prompt);
        Assert.False(t.LimitHit);
        Assert.Null(t.LimitResetsAt);
        t.Apply("""{"type":"assistant","message":{"id":"m2","model":"claude-haiku-5-5","content":[{"type":"text","text":"Sigo."}]}}""");
        t.Apply(Result("Sigo.", failed: false));
        Assert.False(t.LimitHit);
    }

    [Fact]
    public void LoLeidoDeAntesNoDejaUnLimitePendiente()
    {
        var t = new AgentTranscript();
        t.Apply(Synthetic("You've hit your limit"));
        t.EndReplay("s-1");
        t.Ask("Hola");
        t.Apply("""{"type":"assistant","message":{"id":"m3","model":"claude-haiku-5-5","content":[{"type":"text","text":"Hola."}]}}""");
        t.Apply(Result("Hola.", failed: false));

        Assert.False(t.LimitHit);
    }

    [Fact]
    public void ElAvisoDelContextoNoEsUnLimiteDeUso()
    {
        var t = Started();
        t.Apply("""{"type":"assistant","message":{"id":"m9","model":"<synthetic>","content":[{"type":"text","text":"Context limit reached · /compact or /clear to continue"}]}}""");
        t.Apply(Result("Context limit reached · /compact or /clear to continue", failed: true));

        Assert.False(t.LimitHit);
        Assert.Null(t.LimitResetsAt);
    }

    [Fact]
    public void ElAvisoDeCincoHorasLoReconoceElRechazo()
    {
        // El texto solo no alcanza («limit reached» sin hora después de la barra): cuenta por el rechazo de Claude Code.
        var t = Started();
        t.Apply(Limits("""{"type":"rate_limit_event","rate_limit_info":{"status":"rejected","resetsAt":@R,"unifiedWindows":{"five_hour":{"utilization":1.0,"resetsAt":@R,"status":"rejected"}}}}"""));
        t.Apply(Synthetic("5-hour limit reached ∙ resets 3pm"));
        t.Apply(Result("5-hour limit reached ∙ resets 3pm", failed: true));

        Assert.True(t.LimitHit);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(Resets), t.LimitResetsAt);
    }

    // ── El modelo y el modo con que se retoma ──────────────────────────────────────────────

    [Fact]
    public void ModelEnLaCajaCambiaElModeloConQueSeRetoma()
    {
        Assert.Equal(("sonnet", true), TerminalAgent.ModelCommand("/model sonnet")!.Value);
        Assert.Equal(("opus[1m]", true), TerminalAgent.ModelCommand("  /model opus[1m]  ")!.Value);
        Assert.Equal(((string?)null, true), TerminalAgent.ModelCommand("/model default")!.Value);
        Assert.Null(TerminalAgent.ModelCommand("/model"));
        Assert.Null(TerminalAgent.ModelCommand("/models sonnet"));
        Assert.Null(TerminalAgent.ModelCommand("/model sonnet;rm"));
        Assert.Null(TerminalAgent.ModelCommand("usa el modelo sonnet"));
    }

    [Fact]
    public void AlRetomarseVuelvenSuConversacionSuModeloYSuEsfuerzo()
    {
        const string id = "7d0f5a3e-2b1c-4e8a-9f60-1c2d3e4f5a6b";
        var o = new AgentOptions(@"C:\proyecto", Model: "haiku", Effort: "low", Kind: AgentKinds.Claude);

        // Con /model sonnet en la caja (o el menú), se retoma con sonnet y el esfuerzo que tenía.
        var args = TerminalAgent.Arguments(TerminalAgent.ResumeOptions(o, id, TerminalAgent.ModelCommand("/model sonnet")!.Value, "high", null));
        Assert.Equal(["--model", "sonnet"], args.SkipWhile(a => a != "--model").Take(2));
        Assert.Equal(["--effort", "high"], args.SkipWhile(a => a != "--effort").Take(2));
        Assert.Equal(["--resume", id], args.SkipWhile(a => a != "--resume").Take(2));
        Assert.DoesNotContain("--permission-mode", args);

        // Sin elegir otro, el de al abrirla; con /model default, el de la cuenta (sin --model).
        Assert.Equal("haiku", TerminalAgent.ResumeOptions(o, id, default, null, null).Model);
        Assert.DoesNotContain("--model", TerminalAgent.Arguments(TerminalAgent.ResumeOptions(o, id, (null, true), null, null)));
        // Con el modo real de la sesión.
        var plan = TerminalAgent.Arguments(TerminalAgent.ResumeOptions(o, id, default, null, "plan"));
        Assert.Equal(["--permission-mode", "plan"], plan.SkipWhile(a => a != "--permission-mode").Take(2));
    }

    [Fact]
    public void AlRetomarseVuelveElModoRealDeLaSesion()
    {
        // Sigue a la sesión y el modo no cambió: Claude Code vuelve a poner el de su configuración.
        Assert.Null(TerminalAgent.ResumeMode(followsSession: true, actual: "default", sessionMode: "default", chosen: null));
        // Cambió en la sesión (al aprobar un plan, por ejemplo): se retoma con ese, aunque la pestaña siga a la sesión.
        Assert.Equal("acceptEdits", TerminalAgent.ResumeMode(true, "acceptEdits", "default", null));
        Assert.Equal("plan", TerminalAgent.ResumeMode(false, "plan", "default", "acceptEdits"));
        // bypassPermissions no se elige en Claupet ni se pasa por la línea de comandos: lo pone la configuración de Claude
        // Code, que lo vuelve a poner al retomar sin --permission-mode.
        Assert.Null(TerminalAgent.ResumeMode(true, "bypassPermissions", "bypassPermissions", null));
        Assert.Null(TerminalAgent.ResumeMode(false, "bypassPermissions", "bypassPermissions", "acceptEdits"));
        Assert.DoesNotContain("--permission-mode", TerminalAgent.Arguments(new AgentOptions(@"C:\proyecto", PermissionMode: null)));
        // Sin modo conocido: el elegido en la pestaña.
        Assert.Equal("acceptEdits", TerminalAgent.ResumeMode(false, null, null, "acceptEdits"));
        Assert.Null(TerminalAgent.ResumeMode(true, null, null, null));
    }

    [Fact]
    public void SinProcesoNoSePausa()
    {
        using var agent = new TerminalAgent(new AgentOptions(@"C:\proyecto", Kind: AgentKinds.Claude), action => action());
        Assert.False(agent.Hibernate(followsSession: true, "pausada"));
        Assert.False(agent.Paused);
    }

    // ── En la Terminal (sin pantalla), con su propio reloj y ajustes fijos ─────────────────

    /// <summary>
    /// Una Terminal en una ventana sin pantalla, con el reloj que diga la prueba (de esa Terminal: otra prueba que corre a
    /// la vez no lo comparte) y los ajustes fijados aquí, sin leer terminal.json.
    /// </summary>
    static (TerminalPane Pane, Avalonia.Controls.Window Window) Shown(Func<DateTimeOffset> clock)
    {
        var pane = new TerminalPane { Clock = clock };
        pane.UseLook(new TerminalLook { HibernateIdle = true, HibernateMinutes = 30, ContinueAfterLimit = true });
        var window = new Avalonia.Controls.Window { Width = 520, Height = 800, Content = pane };
        window.Show();
        Headless.Frame(window);
        return (pane, window);
    }

    static TerminalPane.Tab ClaudeTab() =>
        new(new TerminalAgent(new AgentOptions(Path.GetTempPath(), Kind: AgentKinds.Claude), a => a()), "cuenta");

    /// <summary>Un turno que se cortó por el límite, con el reinicio dentro de 2 horas.</summary>
    static void CutByLimit(TerminalPane.Tab tab)
    {
        tab.Agent.Transcript.Ask("Sigue con la tarea");
        tab.Agent.Transcript.Apply(Result($"Claude AI usage limit reached|{Now.AddHours(2).ToUnixTimeSeconds()}", failed: true));
    }

    static Avalonia.Controls.TextBox Box(TerminalPane pane) =>
        Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(pane).OfType<Avalonia.Controls.TextBox>().First(t => t.AcceptsReturn);

    [Fact]
    public void LaFranjaDelLimiteSeVeYSeCancela() => Headless.Run(() =>
    {
        var now = Now;
        var (pane, window) = Shown(() => now);
        try
        {
            var tab = ClaudeTab();
            pane.Add(tab);
            CutByLimit(tab);

            pane.ScheduleContinue(tab);
            Assert.Equal(Now.AddHours(2).AddMinutes(1), tab.ContinueAt);
            Assert.True(pane.LimitShown);

            pane.CancelContinue(tab);
            Assert.Null(tab.ContinueAt);
            Assert.False(pane.LimitShown);

            // A la hora de seguir, sin nada escrito y con el agente sin abrir, no se manda nada y ya no queda programado.
            pane.ScheduleContinue(tab);
            now = Now.AddHours(3);
            pane.CheckIdle();
            Assert.Null(tab.ContinueAt);
            Assert.False(tab.ContinueSkipped);
            Assert.False(pane.LimitShown);
            Assert.DoesNotContain(tab.Agent.Transcript.Blocks, b => b.Kind == AgentBlockKind.Ask && b.Text == LimitResume.Prompt);
            // Sin proceso no hay nada que pausar.
            Assert.False(tab.Hibernated);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void ConTextoSinEnviarEnLaCajaNoSeLePideQueSiga() => Headless.Run(() =>
    {
        var now = Now;
        var (pane, window) = Shown(() => now);
        try
        {
            var tab = ClaudeTab();
            pane.Add(tab);
            CutByLimit(tab);
            pane.ScheduleContinue(tab);
            Box(pane).Text = "a medio escribir";

            now = Now.AddHours(3);
            pane.CheckIdle();
            Assert.Null(tab.ContinueAt);
            Assert.True(tab.ContinueSkipped);
            Assert.True(pane.LimitShown); // la franja dice que no se le pidió
            Assert.DoesNotContain(tab.Agent.Transcript.Blocks, b => b.Kind == AgentBlockKind.Ask && b.Text == LimitResume.Prompt);
            Assert.Equal("a medio escribir", Box(pane).Text);

            pane.CancelContinue(tab); // la × de la franja
            Assert.False(tab.ContinueSkipped);
            Assert.False(pane.LimitShown);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void EnOtraPestanaCuentaLoQueQuedoEscritoEnSuCaja() => Headless.Run(() =>
    {
        var now = Now;
        var (pane, window) = Shown(() => now);
        try
        {
            var cut = ClaudeTab();
            pane.Add(cut);
            CutByLimit(cut);
            pane.ScheduleContinue(cut);
            Box(pane).Text = "lo dejo para después";
            pane.Add(ClaudeTab()); // la primera deja de verse y lo escrito queda guardado en ella
            Assert.Equal("lo dejo para después", cut.Draft);

            now = Now.AddHours(3);
            pane.CheckIdle();
            Assert.Null(cut.ContinueAt);
            Assert.True(cut.ContinueSkipped);
            Assert.DoesNotContain(cut.Agent.Transcript.Blocks, b => b.Kind == AgentBlockKind.Ask && b.Text == LimitResume.Prompt);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void LaPestanaElegidaNoSeVeConLaVentanaMinimizadaUOculta() => Headless.Run(() =>
    {
        var (pane, window) = Shown(() => Now);
        try
        {
            var tab = ClaudeTab();
            pane.Add(tab);
            Assert.True(pane.IdleOf(tab).Visible);

            window.WindowState = Avalonia.Controls.WindowState.Minimized;
            Assert.False(pane.IdleOf(tab).Visible);
            window.WindowState = Avalonia.Controls.WindowState.Normal;
            Assert.True(pane.IdleOf(tab).Visible);

            window.Hide();
            Assert.False(pane.IdleOf(tab).Visible);
        }
        finally { window.Close(); }
    });
}

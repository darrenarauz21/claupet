namespace Claupet.Tests;

/// <summary>
/// La pausa automática y las tareas en segundo plano: una sesión que dejó subagentes trabajando aparte (Agent o Task con
/// run_in_background) no se pausa hasta que terminan, aunque su turno haya terminado y no se vea. Los eventos son los que
/// manda Claude Code (task_started, task_updated, task_notification y el aviso &lt;task-notification&gt;), con JSON de
/// ejemplo, y el reloj siempre es uno fijo.
/// </summary>
public sealed class PausaConTareasTests
{
    static readonly DateTimeOffset Now = new(2026, 12, 7, 15, 0, 0, TimeSpan.Zero);
    static readonly TimeSpan HalfHour = TimeSpan.FromMinutes(30);

    const string Init = """{"type":"system","subtype":"init","cwd":"C:\\proyecto","session_id":"s-1","model":"claude-haiku-5-5","permissionMode":"default"}""";

    /// <summary>El paso que lanza un subagente en segundo plano (@ID: su tool_use_id).</summary>
    static string LaunchAgent(string id, string tool = "Agent", bool background = true) =>
        """{"type":"assistant","message":{"id":"m-@ID","model":"claude-haiku-5-5","content":[{"type":"tool_use","id":"@ID","name":"@TOOL","input":{"description":"Revisar un módulo","prompt":"Revisa el módulo y resume.","subagent_type":"general-purpose"@BG}}]}}"""
            .Replace("@ID", id).Replace("@TOOL", tool).Replace("@BG", background ? ""","run_in_background":true""" : "");

    /// <summary>Lo que devuelve ese paso al instante: el subagente quedó corriendo, con su agentId (el task_id de la tarea).</summary>
    static string Launched(string id, string agentId) =>
        """{"type":"user","message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"@ID","content":[{"type":"text","text":"Async agent launched successfully.\nagentId: @AGENT"}]}]},"tool_use_result":{"status":"async_launched","agentId":"@AGENT","description":"Revisar un módulo"}}"""
            .Replace("@ID", id).Replace("@AGENT", agentId);

    static string TaskStarted(string taskId, string toolUseId, bool background = true) =>
        """{"type":"system","subtype":"task_started","task_id":"@TASK","tool_use_id":"@ID","description":"Revisar un módulo","subagent_type":"general-purpose","is_backgrounded":@BG,"task_type":"local_agent","session_id":"s-1"}"""
            .Replace("@TASK", taskId).Replace("@ID", toolUseId).Replace("@BG", background ? "true" : "false");

    static string TaskNotification(string taskId, string toolUseId, string status = "completed") =>
        """{"type":"system","subtype":"task_notification","task_id":"@TASK","tool_use_id":"@ID","status":"@STATUS","output_file":"","summary":"Revisar un módulo","session_id":"s-1"}"""
            .Replace("@TASK", taskId).Replace("@ID", toolUseId).Replace("@STATUS", status);

    const string Answer = """{"type":"assistant","message":{"id":"m-fin","model":"claude-haiku-5-5","content":[{"type":"text","text":"Lancé los subagentes; aviso cuando terminen."}]}}""";
    const string TurnEnded = """{"type":"result","subtype":"success","is_error":false,"duration_ms":10,"num_turns":1,"total_cost_usd":0,"result":"Lancé los subagentes; aviso cuando terminen."}""";

    static TerminalPane.Tab ClaudeTab() =>
        new(new TerminalAgent(new AgentOptions(Path.GetTempPath(), Kind: AgentKinds.Claude), a => a()), "cuenta");

    /// <summary>
    /// Lo que mira la pausa en esa pestaña, como si su proceso corriera y su conversación se pudiera retomar (en la prueba no
    /// hay Claude Code abierto): así solo cuenta lo demás.
    /// </summary>
    static IdleTab Idle(TerminalPane pane, TerminalPane.Tab tab) => pane.IdleOf(tab) with { Resumable = true, Running = true };

    [Fact]
    public void ConSubagentesEnSegundoPlanoNoSePausaHastaQueTerminan() => Headless.Run(() =>
    {
        var now = Now;
        var pane = new TerminalPane { Clock = () => now };
        pane.UseLook(new TerminalLook { HibernateIdle = true, HibernateMinutes = 30 });
        var window = new Avalonia.Controls.Window { Width = 900, Height = 700, Content = pane };
        window.Show();
        Headless.Frame(window);
        try
        {
            var tab = ClaudeTab();
            pane.Add(tab);
            // Otra pestaña pasa a ser la elegida: la del caso no se ve.
            pane.Add(ClaudeTab());
            var t = tab.Agent.Transcript;
            t.Apply(Init);
            t.Ask("Revisa los dos módulos en paralelo");
            // El caso real: dos subagentes en segundo plano y el turno termina enseguida.
            t.Apply(LaunchAgent("toolu_bg1"));
            t.Apply(TaskStarted("a1", "toolu_bg1"));
            t.Apply(Launched("toolu_bg1", "a1"));
            t.Apply(LaunchAgent("toolu_bg2"));
            t.Apply(TaskStarted("a2", "toolu_bg2"));
            t.Apply(Launched("toolu_bg2", "a2"));
            t.Apply(Answer);
            t.Apply(TurnEnded);
            Assert.False(t.Busy);

            // Pasa el tiempo elegido sin verse ni escribirle: con los subagentes trabajando, no se pausa.
            now = Now.AddMinutes(31);
            Assert.False(Idle(pane, tab).Visible);
            Assert.False(SessionHibernation.Due(Idle(pane, tab), now, HalfHour));

            // Termina uno: el otro sigue.
            t.Apply(TaskNotification("a1", "toolu_bg1"));
            Assert.False(SessionHibernation.Due(Idle(pane, tab), now, HalfHour));

            // Termina el último: ya se puede pausar.
            t.Apply(TaskNotification("a2", "toolu_bg2"));
            Assert.True(SessionHibernation.Due(Idle(pane, tab), now, HalfHour));
        }
        finally
        {
            pane.CloseAll();
            window.Close();
        }
    });

    [Fact]
    public void UnaTareaQueNoDaNoticiasSeOlvidaTrasElTope() => Headless.Run(() =>
    {
        var now = Now;
        var pane = new TerminalPane { Clock = () => now };
        pane.UseLook(new TerminalLook { HibernateIdle = true, HibernateMinutes = 30 });
        var window = new Avalonia.Controls.Window { Width = 900, Height = 700, Content = pane };
        window.Show();
        Headless.Frame(window);
        try
        {
            var tab = ClaudeTab();
            pane.Add(tab);
            pane.Add(ClaudeTab());
            var t = tab.Agent.Transcript;
            t.Apply(Init);
            t.Ask("Revisa el módulo");
            t.Apply(LaunchAgent("toolu_bg1"));
            t.Apply(TaskStarted("a1", "toolu_bg1"));
            t.Apply(Answer);
            t.Apply(TurnEnded);

            // Su aviso de fin nunca llega: retiene la pausa hasta el tope sin noticias, con el reloj de la Terminal.
            now = Now + AgentTranscript.ForgetTasksAfter - TimeSpan.FromMinutes(1);
            Assert.False(SessionHibernation.Due(Idle(pane, tab), now, HalfHour));
            now = Now + AgentTranscript.ForgetTasksAfter;
            Assert.True(SessionHibernation.Due(Idle(pane, tab), now, HalfHour));
        }
        finally
        {
            pane.CloseAll();
            window.Close();
        }
    });

    // ── La cuenta en la conversación (sin Terminal) ────────────────────────────────────────

    /// <summary>Una conversación con un pedido en curso y el reloj que diga la prueba.</summary>
    static AgentTranscript Asked(Func<DateTimeOffset> clock)
    {
        var t = new AgentTranscript { Clock = clock };
        t.Apply(Init);
        t.Ask("Revisa el módulo");
        return t;
    }

    [Fact]
    public void ElRespaldoCuentaElPasoAunqueNoLleguenLosEventos()
    {
        var t = Asked(() => Now);
        // Sin task_started: cuenta por el paso con run_in_background.
        t.Apply(LaunchAgent("toolu_bg1"));
        t.Apply(Launched("toolu_bg1", "a1"));
        t.Apply(Answer);
        t.Apply(TurnEnded);
        Assert.Equal(1, t.TrackedTasks(Now));

        // Claude Code le avisa al modelo con un mensaje: el task-id es el agentId que devolvió el paso.
        t.Apply("""{"type":"user","message":{"role":"user","content":"<task-notification>\n<task-id>a1</task-id>\n<status>completed</status>\n<summary>Agent \"Revisar un módulo\" completed</summary>\n<result>Listo.</result>\n</task-notification>"}}""");
        Assert.Equal(0, t.TrackedTasks(Now));
    }

    [Fact]
    public void ElAvisoEnPartesDeTextoConElPasoTambienLaTermina()
    {
        var t = Asked(() => Now);
        t.Apply(LaunchAgent("toolu_bg1", tool: "Task"));
        t.Apply(TurnEnded);
        Assert.Equal(1, t.TrackedTasks(Now));
        t.Apply("""{"type":"user","message":{"role":"user","content":[{"type":"text","text":"<task-notification>\n<task-id>otro-id</task-id>\n<tool-use-id>toolu_bg1</tool-use-id>\n<status>failed</status>\n<summary>Falló</summary>\n</task-notification>"}]}}""");
        Assert.Equal(0, t.TrackedTasks(Now));
    }

    [Fact]
    public void UnAvisoSinEstadoFinalNoLaTermina()
    {
        var t = Asked(() => Now);
        t.Apply(LaunchAgent("toolu_bg1"));
        t.Apply(TaskStarted("a1", "toolu_bg1"));
        t.Apply(TurnEnded);
        // El aviso de que la persona retomó el subagente: sigue corriendo.
        t.Apply("""{"type":"user","message":{"role":"user","content":"<task-notification>\n<task-id>a1</task-id>\n<summary>Agent \"Revisar un módulo\" was resumed by the user</summary>\n</task-notification>"}}""");
        Assert.Equal(1, t.TrackedTasks(Now));
    }

    [Theory]
    [InlineData("completed", 0)]
    [InlineData("failed", 0)]
    [InlineData("killed", 0)]
    [InlineData("stopped", 0)]
    [InlineData("running", 1)]
    public void TaskUpdatedConEstadoFinalLaTermina(string status, int expected)
    {
        var t = Asked(() => Now);
        t.Apply(TaskStarted("b1", "toolu_bash1"));
        t.Apply(TurnEnded);
        t.Apply("""{"type":"system","subtype":"task_updated","task_id":"b1","patch":{"status":"@S"},"session_id":"s-1"}""".Replace("@S", status));
        Assert.Equal(expected, t.TrackedTasks(Now));
    }

    [Theory]
    [InlineData("completed")]
    [InlineData("failed")]
    [InlineData("stopped")]
    public void TaskNotificationLaTerminaConCualquierEstado(string status)
    {
        var t = Asked(() => Now);
        t.Apply(TaskStarted("a1", "toolu_bg1"));
        t.Apply(TurnEnded);
        Assert.Equal(1, t.TrackedTasks(Now));
        t.Apply(TaskNotification("a1", "toolu_bg1", status));
        Assert.Equal(0, t.TrackedTasks(Now));
    }

    [Fact]
    public void UnSubagenteQueElTurnoEsperaNoCuentaHastaPasarASegundoPlano()
    {
        var t = Asked(() => Now);
        t.Apply(LaunchAgent("toolu_fg1", background: false));
        t.Apply(TaskStarted("a1", "toolu_fg1", background: false));
        Assert.Equal(0, t.TrackedTasks(Now));
        t.Apply("""{"type":"system","subtype":"task_updated","task_id":"a1","patch":{"is_backgrounded":true},"session_id":"s-1"}""");
        Assert.Equal(1, t.TrackedTasks(Now));
    }

    [Fact]
    public void UnSubagenteQueYaTerminoOQueNoSeLanzoNoCuenta()
    {
        var t = Asked(() => Now);
        // Se negó el permiso o falló al lanzarse: el paso vuelve con error.
        t.Apply(LaunchAgent("toolu_bg1"));
        t.Apply("""{"type":"user","message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"toolu_bg1","is_error":true,"content":"Background agents cannot be started in this session right now."}]}}""");
        Assert.Equal(0, t.TrackedTasks(Now));

        // Corrió sin segundo plano: el paso vuelve con su resultado (status completed).
        t.Apply(LaunchAgent("toolu_bg2"));
        t.Apply("""{"type":"user","message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"toolu_bg2","content":"Listo."}]},"tool_use_result":{"status":"completed","agentId":"a2"}}""");
        Assert.Equal(0, t.TrackedTasks(Now));
    }

    [Fact]
    public void AlArrancarOtroProcesoLasCuentasEmpiezanDeCero()
    {
        var t = Asked(() => Now);
        t.Apply(LaunchAgent("toolu_bg1"));
        t.Apply(TaskStarted("a1", "toolu_bg1"));
        t.Apply("""{"type":"system","subtype":"background_tasks_changed","tasks":[{"task_id":"a1","task_type":"local_agent","description":"Revisar un módulo"}]}""");
        t.Apply(TurnEnded);
        Assert.Equal(1, t.TrackedTasks(Now));
        Assert.Equal(1, t.BackgroundTasks);

        // Se retoma (o se reinicia): lo que corría murió con el proceso anterior.
        t.NewProcess();
        Assert.Equal(0, t.TrackedTasks(Now));
        Assert.Equal(0, t.BackgroundTasks);
    }

    [Fact]
    public void LoLeidoDeUnaSesionAnteriorNoCuenta()
    {
        var t = new AgentTranscript { Clock = () => Now };
        t.Apply(LaunchAgent("toolu_bg1"));
        t.EndReplay("s-1");
        Assert.Equal(0, t.TrackedTasks(Now));
    }

    [Fact]
    public void LasNoticiasPostergaElOlvido()
    {
        var now = Now;
        var t = Asked(() => now);
        t.Apply(LaunchAgent("toolu_bg1"));
        t.Apply(TaskStarted("a1", "toolu_bg1"));
        t.Apply(LaunchAgent("toolu_bg2"));
        t.Apply(TaskStarted("a2", "toolu_bg2"));
        t.Apply(TurnEnded);

        // A las 5 horas, uno avisa su avance y el otro escribe en su carril.
        now = Now.AddHours(5);
        t.Apply("""{"type":"system","subtype":"task_progress","task_id":"a1","tool_use_id":"toolu_bg1","description":"Revisar un módulo","usage":{"total_tokens":1200,"tool_uses":4,"duration_ms":18000000},"session_id":"s-1"}""");
        t.Apply("""{"type":"assistant","parent_tool_use_id":"toolu_bg2","message":{"id":"sub-1","model":"claude-haiku-5-5","content":[{"type":"text","text":"Sigo revisando."}]}}""");

        var later = Now + AgentTranscript.ForgetTasksAfter;
        Assert.Equal(2, t.TrackedTasks(later));
        // Seis horas después de sus últimas noticias, ya no.
        Assert.Equal(0, t.TrackedTasks(Now.AddHours(5) + AgentTranscript.ForgetTasksAfter));
    }

    [Fact]
    public void NoSeOlvidaMientrasTrabajaOClaudeCodeLaLista()
    {
        var t = Asked(() => Now);
        t.Apply(LaunchAgent("toolu_bg1"));
        t.Apply(TaskStarted("a1", "toolu_bg1"));
        var muchLater = Now + AgentTranscript.ForgetTasksAfter + TimeSpan.FromHours(1);
        // El turno sigue en curso.
        Assert.True(t.Busy);
        Assert.Equal(1, t.TrackedTasks(muchLater));

        // Terminó el turno, pero background_tasks_changed todavía la lista.
        t.Apply("""{"type":"system","subtype":"background_tasks_changed","tasks":[{"task_id":"a1","task_type":"local_agent","description":"Revisar un módulo"}]}""");
        t.Apply(TurnEnded);
        Assert.Equal(1, t.TrackedTasks(muchLater));

        t.Apply("""{"type":"system","subtype":"background_tasks_changed","tasks":[]}""");
        Assert.Equal(0, t.TrackedTasks(muchLater));
    }

    [Fact]
    public void UnComandoEnSegundoPlanoTambienCuenta()
    {
        var t = Asked(() => Now);
        t.Apply("""{"type":"assistant","message":{"id":"m-b","model":"claude-haiku-5-5","content":[{"type":"tool_use","id":"toolu_bash1","name":"Bash","input":{"command":"npm run dev","run_in_background":true}}]}}""");
        t.Apply("""{"type":"system","subtype":"task_started","task_id":"bx1","tool_use_id":"toolu_bash1","description":"npm run dev","is_backgrounded":true,"task_type":"local_bash","session_id":"s-1"}""");
        t.Apply("""{"type":"user","message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"toolu_bash1","content":"Command running in background with ID: bx1"}]},"tool_use_result":{"stdout":"","stderr":"","backgroundTaskId":"bx1"}}""");
        t.Apply(TurnEnded);
        Assert.Equal(1, t.TrackedTasks(Now));
        t.Apply(TaskNotification("bx1", "toolu_bash1", "stopped"));
        Assert.Equal(0, t.TrackedTasks(Now));
    }

    [Fact]
    public void LaPausaMiraLasDosCuentas()
    {
        var quiet = new IdleTab(Resumable: true, Running: true, Busy: false, AwaitingAnswer: false, Visible: false,
            BackgroundTasks: 0, SpecialistsRunning: false, MessagesWaiting: false, QuietSince: Now.AddMinutes(-31));
        Assert.True(SessionHibernation.Due(quiet, Now, HalfHour));
        Assert.False(SessionHibernation.Due(quiet with { TrackedTasks = 1 }, Now, HalfHour));
        Assert.False(SessionHibernation.Due(quiet with { BackgroundTasks = 1 }, Now, HalfHour));
    }
}

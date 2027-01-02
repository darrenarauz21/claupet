using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Window = Avalonia.Controls.Window;

namespace Claupet.Tests;

/// <summary>
/// Las medidas de la Terminal (herramientas/medir_terminal.py las corre y resume): no comprueban tiempos, que dependen del
/// equipo. Sin CLAUPET_MEDIR no hacen nada, así la suite no tarda más. Los datos salen de aquí: siempre los mismos.
/// </summary>
public sealed class MedirTerminal
{
    static readonly string? Output = Environment.GetEnvironmentVariable("CLAUPET_MEDIR");

    /// <summary>Agrega las medidas de un caso al archivo de esta vuelta.</summary>
    static void Save(string test, params (string Name, double Value)[] values) =>
        File.AppendAllText(Output!, JsonSerializer.Serialize(new { caso = test, medidas = values.ToDictionary(v => v.Name, v => Math.Round(v.Value, 2)) }) + "\n");

    static double Ms(long since) => Stopwatch.GetElapsedTime(since).TotalMilliseconds;

    // ── El agente: del proceso al texto ──────────────────────────────────────────────────────

    const int Pieces = 4000;

    /// <summary>Un agente de mentira que habla ACP como los de verdad: responde al instante, así se mide a Claupet y no al modelo.</summary>
    const string Fake = """
        const out = o => process.stdout.write(JSON.stringify({ jsonrpc: '2.0', ...o }) + '\n');
        require('readline').createInterface({ input: process.stdin }).on('line', line => {
          const m = JSON.parse(line);
          if (m.method === 'initialize') out({ id: m.id, result: { protocolVersion: 1, agentCapabilities: {}, authMethods: [] } });
          else if (m.method === 'session/new') out({ id: m.id, result: { sessionId: 'medir' } });
          else if (m.method === 'session/prompt') {
            const pieces = JSON.stringify(m.params.prompt).includes('mucho') ? PIECES : 1;
            for (let i = 0; i < pieces; i++)
              out({ method: 'session/update', params: { sessionId: 'medir', update: { sessionUpdate: 'agent_message_chunk', content: { type: 'text', text: 'palabra ' + i + (i % 12 ? ' ' : '.\n\n') } } } });
            out({ id: m.id, result: { stopReason: 'end_turn' } });
          } else if (m.id !== undefined && m.method) out({ id: m.id, result: {} });
        });
        """;

    [Fact]
    public async Task Agente()
    {
        if (Output is null) return;
        Assert.True(AgentDriver.OnPath("node") is not null, "El agente de prueba corre en Node.");
        using var dir = new TempDir();
        dir.Write("node_modules/falso/cli.js", Fake.Replace("PIECES", Pieces.ToString(CultureInfo.InvariantCulture)));
        if (OperatingSystem.IsWindows()) dir.Write("gemini.cmd", "@node \"%dp0%\\node_modules\\falso\\cli.js\" %*\r\n");
        else File.SetUnixFileMode(dir.Write("gemini", $"#!/bin/sh\nexec node '{dir["node_modules/falso/cli.js"]}'\n"), UnixFileMode.UserRead | UnixFileMode.UserExecute);
        var path = Environment.GetEnvironmentVariable("PATH");
        Environment.SetEnvironmentVariable("PATH", dir.Path + Path.PathSeparator + path);
        try
        {
            // Lo que tarda Node por su cuenta: no es de Claupet.
            var bare = Stopwatch.GetTimestamp();
            using (var node = Process.Start(new ProcessStartInfo(AgentDriver.OnPath("node")!, ["-e", "0"]) { UseShellExecute = false, CreateNoWindow = true })!) await node.WaitForExitAsync();
            var runtime = Ms(bare);

            // El hilo de la interfaz, sin interfaz: una cola que toma lo que llega.
            // No se libera: el agente avisa que cerró un poco después de terminar.
            var queue = new System.Collections.Concurrent.BlockingCollection<Action>();
            var ui = new Thread(() => { foreach (var action in queue.GetConsumingEnumerable()) action(); }) { IsBackground = true };
            ui.Start();
            var agent = new TerminalAgent(new AgentOptions(dir.Path, Kind: AgentKinds.Gemini), queue.Add);
            TaskCompletionSource ready = new(), first = new(), done = new(), much = new();
            agent.Changed += changed =>
            {
                if (agent.Transcript.SessionId is not null) ready.TrySetResult();
                if (changed.Any(b => b.Kind == AgentBlockKind.Say)) first.TrySetResult();
                if (changed.Any(b => b.Kind == AgentBlockKind.Done)) (done.Task.IsCompleted ? much : done).TrySetResult();
            };
            var start = Stopwatch.GetTimestamp();
            queue.Add(agent.Start);
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(30));
            var opened = Ms(start);
            start = Stopwatch.GetTimestamp();
            queue.Add(() => agent.Send("hola"));
            await first.Task.WaitAsync(TimeSpan.FromSeconds(30));
            var shown = Ms(start);
            await done.Task.WaitAsync(TimeSpan.FromSeconds(30));
            start = Stopwatch.GetTimestamp();
            queue.Add(() => agent.Send("mucho"));
            await much.Task.WaitAsync(TimeSpan.FromSeconds(60));
            Save("agente", ("solo_node_ms", runtime), ("abrir_ms", opened), ("primera_salida_ms", shown), ("leer_4000_partes_ms", Ms(start)));
            queue.Add(agent.Dispose);
        }
        finally { Environment.SetEnvironmentVariable("PATH", path); }
    }

    // ── El shell ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Shell()
    {
        if (Output is null) return;
        using var dir = new TempDir();
        var lines = string.Concat(Enumerable.Range(0, 20_000).Select(i => $"{i:00000} compilando Componente{i % 97}.cs con advertencias y un texto de relleno\n"));
        var file = dir.Write("salida.txt", lines);
        var choice = Shells.Available()[0];
        var gate = new object();
        using var shell = new ShellSession(choice, dir.Path, action => { lock (gate) action(); });
        TaskCompletionSource prompt = new(), first = new(), done = new();
        var sent = false;
        shell.Changed += _ =>
        {
            if (!sent) return;
            if (shell.Transcript.Blocks.LastOrDefault()?.Output.Contains("00000 ") == true) first.TrySetResult();
            if (!shell.Transcript.Busy) done.TrySetResult();
        };
        var start = Stopwatch.GetTimestamp();
        shell.Start();
        _ = Task.Run(async () => { while (shell.Transcript.Cwd is null) await Task.Delay(2); prompt.TrySetResult(); });
        await prompt.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var opened = Ms(start);
        start = Stopwatch.GetTimestamp();
        lock (gate) { sent = true; shell.Send($"cat '{file}'"); }
        await first.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var shown = Ms(start);
        await done.Task.WaitAsync(TimeSpan.FromSeconds(90));
        Save("shell", ("abrir_ms", opened), ("primera_salida_ms", shown), ("leer_20000_lineas_ms", Ms(start)));
    }

    // ── La ventana ───────────────────────────────────────────────────────────────────────────

    static string Json(string text) => JsonSerializer.Serialize(text);

    /// <summary>Una conversación de tantos turnos: un pedido, dos pasos y una respuesta con lista y código.</summary>
    static IEnumerable<string> Turn(int i) =>
    [
        $$$"""{"type":"assistant","message":{"id":"p{{{i}}}","content":[{"type":"tool_use","id":"r{{{i}}}","name":"Read","input":{"file_path":"src/Archivo{{{i}}}.cs"}},{"type":"tool_use","id":"g{{{i}}}","name":"Grep","input":{"pattern":"Metodo{{{i}}}"}}]}}""",
        $$$"""{"type":"user","message":{"content":[{"type":"tool_result","tool_use_id":"r{{{i}}}","content":"class Archivo{{{i}}} { }"},{"type":"tool_result","tool_use_id":"g{{{i}}}","content":"src/Archivo{{{i}}}.cs:12"}]}}""",
        $$$"""{"type":"assistant","message":{"id":"m{{{i}}}","content":[{"type":"text","text":{{{Json($"Revisé **Archivo{i}** y encontré dos cosas:\n\n- El método no libera el recurso.\n- Falta una prueba.\n\n```csharp\nusing var archivo = File.OpenRead(ruta);\nreturn Leer(archivo, {i});\n```\n\nCon eso queda cerrado.")}}}}]}}""",
        """{"type":"result","subtype":"success","is_error":false,"duration_ms":10,"num_turns":2,"total_cost_usd":0.01}""",
    ];

    static TerminalPane.Tab Conversation(string folder, int turns)
    {
        var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(folder), a => a()), "cuenta");
        for (var i = 0; i < turns; i++)
        {
            tab.Agent.Transcript.Ask($"revisa el archivo {i}");
            foreach (var line in Turn(i)) tab.Agent.Transcript.Apply(line);
        }
        return tab;
    }

    static (string, double)[] Frames(string name, List<double> times)
    {
        times.Sort();
        return [(name + "_media_ms", times.Average()), (name + "_mediana_ms", times[times.Count / 2]), (name + "_p95_ms", times[times.Count * 95 / 100]), (name + "_max_ms", times[^1]),
            (name + "_mas_de_16ms", times.Count(t => t > 16.7) * 100.0 / times.Count)];
    }

    /// <summary>Espera al cuadro siguiente, a 60 por segundo: lo que se pinta cada tanto tiempo se pinta tantas veces como en la app.</summary>
    static void Pace(long start)
    {
        var left = 1000 / 60.0 - Ms(start);
        if (left > 0) Thread.Sleep(TimeSpan.FromMilliseconds(left));
    }

    /// <summary>
    /// Sin las animaciones: sin pantalla no hay un reloj que marque los cuadros, y el círculo que gira hace que cada captura
    /// dibuje muchas veces (unos 300 ms en una ventana vacía; girándolo a mano, 11). Taparía lo que cuesta la salida.
    /// </summary>
    static void In(Action<TerminalPane, Window, TempDir> body) => Headless.Run(() =>
    {
        using var dir = new TempDir();
        var pane = new TerminalPane();
        var animate = TerminalPane.Animate;
        TerminalPane.Animate = false; // después de crear el panel, que lo toma de los ajustes
        var window = new Window { Width = 1400, Height = 900, Content = pane };
        window.Show();
        Headless.Frame(window);
        try { body(pane, window, dir); }
        finally { TerminalPane.Animate = animate; pane.CloseAll(); window.Close(); }
    });

    /// <summary>Abrir una conversación larga, y cada cuadro mientras llega una respuesta: 200 letras por cuadro, unas 12 000 por segundo.
    /// Se hace dos veces y cuenta la segunda: en la primera, .NET todavía compila el código y todo tarda el triple.</summary>
    [Fact]
    public void Cuadros()
    {
        if (Output is null) return;
        In((pane, window, dir) =>
        {
            var cold = 0d;
            foreach (var warm in new[] { false, true })
            {
                var tab = Conversation(dir.Path, 250);
                var start = Stopwatch.GetTimestamp();
                pane.Add(tab);
                Headless.Frame(window);
                var opened = Ms(start);

                List<double> still = [], busy = [];
                for (var i = 0; i < 30; i++) { start = Stopwatch.GetTimestamp(); Headless.Frame(window); still.Add(Ms(start)); }
                tab.Agent.Changed += changed => pane.OnChanged(tab, changed);
                tab.Agent.Transcript.Ask("explica todo");
                tab.Agent.Received("""{"type":"stream_event","event":{"type":"message_start","message":{"id":"larga"}}}""");
                tab.Agent.Received("""{"type":"stream_event","event":{"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}}""");
                for (var i = 0; i < 300; i++)
                {
                    start = Stopwatch.GetTimestamp();
                    for (var j = 0; j < 5; j++)
                    {
                        var end = j < 4 ? " " : i % 10 == 9 ? ".\n\n- " : ".\n";
                        var delta = new { type = "stream_event", @event = new { type = "content_block_delta", index = 0, delta = new { type = "text_delta", text = $"palabras **{i}** de una respuesta larga{end}" } } };
                        tab.Agent.Received(JsonSerializer.Serialize(delta));
                    }
                    Headless.Frame(window);
                    busy.Add(Ms(start));
                    Pace(start);
                }
                Assert.Contains("299", tab.Agent.Transcript.Blocks[^1].Text);
                if (!warm) { cold = opened; continue; }
                Save("cuadros", [("abrir_250_turnos_en_frio_ms", cold), ("abrir_250_turnos_ms", opened), .. Frames("quieto", still), .. Frames("respuesta", busy)]);
            }
        });
    }

    /// <summary>Cada cuadro mientras un comando escribe: 200 líneas por cuadro, unas 12 000 por segundo. También cuenta la segunda vez.</summary>
    [Fact]
    public void CuadrosDelShell()
    {
        if (Output is null) return;
        In((pane, window, dir) =>
        {
            foreach (var warm in new[] { false, true })
            {
                var shell = new ShellSession(new ShellChoice(ShellKind.PowerShell, "PowerShell", "pwsh.exe"), dir.Path, a => a());
                var tab = new TerminalPane.Tab(new TerminalAgent(new AgentOptions(dir.Path), _ => { }), "PowerShell") { Shell = shell };
                pane.Add(tab);
                // Las marcas que pinta el shell con la integración: el prompt, el eco del comando y el comienzo de su salida.
                shell.Transcript.Apply("\x1b]133;A\aPS> \x1b]133;B\a");
                pane.OnShellChanged(tab, [shell.Transcript.Begin("compilar")]);
                shell.Transcript.Apply("compilar\r\n\x1b]133;C\a");
                Headless.Frame(window);
                List<double> busy = [], read = [];
                for (var i = 0; i < 120; i++)
                {
                    var text = string.Concat(Enumerable.Range(i * 200, 200).Select(n => $"{n:00000} \x1b[33mcompilando\x1b[0m Componente{n % 97}.cs con un texto de relleno\r\n"));
                    var start = Stopwatch.GetTimestamp();
                    var changed = shell.Transcript.Apply(text);
                    read.Add(Ms(start));
                    pane.OnShellChanged(tab, changed);
                    Headless.Frame(window);
                    busy.Add(Ms(start));
                    Pace(start);
                }
                Assert.Contains("23999", shell.Transcript.Blocks[^1].Output);
                if (warm) Save("cuadros-shell", [("leer_mediana_ms", read.Order().ElementAt(60)), .. Frames("salida", busy)]);
            }
        });
    }

    /// <summary>Lo que ocupa cada sesión dentro de Claupet: sus datos y, además, su vista cuando se mira. El proceso del agente va aparte.</summary>
    [Fact]
    public void Memoria()
    {
        if (Output is null) return;
        In((pane, window, dir) =>
        {
            const int sessions = 8;
            static double Used() { for (var i = 0; i < 2; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); } return GC.GetTotalMemory(true) / 1024.0; }
            pane.Add(Conversation(dir.Path, 1)); // lo que se crea una sola vez, no cuenta
            Headless.Frame(window);
            var before = Used();
            var tabs = Enumerable.Range(0, sessions).Select(_ => Conversation(dir.Path, 250)).ToList();
            var data = Used() - before;
            foreach (var tab in tabs) { pane.Add(tab); Headless.Frame(window); }
            var all = Used() - before;
            Save("memoria", ("datos_por_sesion_kb", data / sessions), ("con_la_abierta_kb", all), ("vista_de_la_abierta_kb", all - data));
            GC.KeepAlive(tabs);
        });
    }
}

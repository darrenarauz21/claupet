using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claupet.Tests;

/// <summary>
/// Lo que se lee una sola vez da lo mismo que antes: cada línea del historial de una sesión, los archivos de otros agentes
/// que no cambiaron y la cuenta de sus eventos.
/// </summary>
public sealed class LecturaUnaVezTests : IDisposable
{
    readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    /// <summary>Como llega en vivo: el detalle, con el nombre que usa la salida de Claude Code.</summary>
    static string AsLive(string line)
    {
        var node = JsonNode.Parse(line)!.AsObject();
        if (node["toolUseResult"] is { } detail) node["tool_use_result"] = detail.DeepClone();
        return node.ToJsonString();
    }

    static void Recorded(AgentTranscript transcript, string line)
    {
        using var doc = JsonDocument.Parse(line);
        transcript.ApplyRecorded(doc.RootElement);
    }

    static string Shape(AgentTranscript transcript) => JsonSerializer.Serialize(transcript.Blocks.Select(b =>
        new { b.Kind, b.Id, b.Text, b.Tool, b.State, b.Output, b.Diff, b.Added, b.Removed, b.Started, b.Finished }));

    [Fact]
    public void UnaLineaGuardadaDaLosMismosBloquesQueEnVivo()
    {
        string[] lines =
        [
            """{"type":"assistant","timestamp":"2026-12-08T15:00:00Z","message":{"id":"m1","content":[{"type":"text","text":"Lo cambio."},{"type":"tool_use","id":"e-1","name":"Edit","input":{"file_path":"/a.cs","old_string":"uno","new_string":"dos"}}]}}""",
            """{"type":"user","timestamp":"2026-12-08T15:00:02Z","message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"e-1","content":"Listo."}]},"toolUseResult":{"filePath":"/a.cs","structuredPatch":[{"lines":[" igual","-uno","+dos","+tres"]}]}}""",
            """{"type":"assistant","timestamp":"2026-12-08T15:00:03Z","message":{"id":"m2","content":[{"type":"tool_use","id":"b-1","name":"Bash","input":{"command":"dotnet test"}}]}}""",
            """{"type":"user","timestamp":"2026-12-08T15:00:09Z","message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"b-1","is_error":true,"content":"Falló."}]},"toolUseResult":"Error: Falló."}""",
        ];
        AgentTranscript live = new(), recorded = new();
        foreach (var line in lines)
        {
            live.Apply(AsLive(line));
            Recorded(recorded, line);
        }
        Assert.Equal(Shape(live), Shape(recorded));
        var edit = recorded.StepById("e-1")!;
        Assert.Equal((2, 1, StepState.Done), (edit.Added, edit.Removed, edit.State));
        Assert.Equal(StepState.Failed, recorded.StepById("b-1")!.State);
    }

    [Theory]
    [InlineData("completed", 0)] // corrió sin segundo plano: ya terminó
    [InlineData("async_launched", 1)] // sigue corriendo
    public void ElEstadoDeUnaTareaTambienSaleDeLaLineaGuardada(string status, int left)
    {
        var t = new AgentTranscript();
        t.Ask("revisa");
        Recorded(t, """{"type":"assistant","message":{"id":"m1","content":[{"type":"tool_use","id":"task-1","name":"Agent","input":{"description":"Revisar","run_in_background":true}}]}}""");
        Assert.Equal(1, t.TrackedTasks(DateTimeOffset.Now));
        Recorded(t, """{"type":"user","message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"task-1","content":"ok"}]},"toolUseResult":{"status":"ESTADO","agentId":"a-1"}}""".Replace("ESTADO", status));
        Assert.Equal(left, t.TrackedTasks(DateTimeOffset.Now));
        // El aviso del final trae solo el agentId, que se anotó de esa línea.
        Recorded(t, """{"type":"user","message":{"role":"user","content":"<task-notification><task-id>a-1</task-id><status>completed</status></task-notification>"}}""");
        Assert.Equal(0, t.TrackedTasks(DateTimeOffset.Now));
    }

    [Fact]
    public void UnArchivoSeVuelveALeerSoloSiCambio()
    {
        var file = _dir["sesion.jsonl"];
        File.WriteAllText(file, "uno");
        var reads = 0;
        var results = new FileResults<string>();
        string Get() => results.Get(new FileInfo(file), f => { reads++; return File.ReadAllText(f.FullName); });

        Assert.Equal("uno", Get());
        Assert.Equal("uno", Get());
        Assert.Equal(1, reads);
        File.AppendAllText(file, " y dos");
        Assert.Equal("uno y dos", Get());
        Assert.Equal(2, reads);
    }

    [Fact]
    public void LoQueSeEscribeConElArchivoAbiertoTambienSeLee()
    {
        // Codex no cierra su archivo mientras la sesión sigue, y Windows no actualiza el tamaño que da la lista de la carpeta.
        using var stream = new FileStream(_dir["rollout-1.jsonl"], FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        void Append(string text)
        {
            stream.Write(System.Text.Encoding.UTF8.GetBytes(text + "\n"));
            stream.Flush();
        }
        var results = new FileResults<int>();
        int Get() => results.Get(Assert.Single(Agents.Newest(_dir.Path, "rollout-*.jsonl", 1)), f => Agents.CountLines(f.FullName));

        Append("{\"a\":1}");
        Assert.Equal(1, Get());
        Assert.Equal(1, Get()); // leerlo pone al día la lista; desde aquí ya no cambia sola
        Append("{\"b\":2}");
        Assert.Equal(2, Get());
    }

    [Fact]
    public void ContarLasLineasDaLasMismasQueLeerlas()
    {
        var file = _dir["events.jsonl"];
        File.WriteAllLines(file, ["{\"a\":1}", "", "hola", "{rota", "[1]", "{\"b\":2}"]);
        Assert.Equal(2, Agents.CountLines(file));
        Assert.Equal(Agents.Lines(file).Count(), Agents.CountLines(file));
    }
}

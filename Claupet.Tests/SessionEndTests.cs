using System.Text;

namespace Claupet.Tests;

/// <summary>
/// «Terminó hace…» (Actividad, la isla, los flujos y el chat). Las sesiones que abre Claupet (entrypoint sdk-cli) no
/// escriben turn_duration: la hora de fin sale de la última línea de la conversación, no de cuando se abrió el proceso.
/// </summary>
public sealed class SessionEndTests
{
    const string Session = "7a1c2e3f-2222-4333-8444-955556666777";

    static void WithSession(string? transcript, DateTimeOffset statusAt, Action<SessionInfo> check)
    {
        var dir = Path.Combine(Path.GetTempPath(), "claupet-fin-" + Guid.NewGuid().ToString("N"));
        try
        {
            var account = new Account { Label = "prueba", ConfigDir = dir };
            var pid = Environment.ProcessId;
            Directory.CreateDirectory(Path.Combine(dir, "sessions"));
            var ms = statusAt.ToUnixTimeMilliseconds();
            File.WriteAllText(Path.Combine(dir, "sessions", pid + ".json"),
                $$"""{"pid":{{pid}},"sessionId":"{{Session}}","cwd":"C:\\repo","status":"idle","entrypoint":"sdk-cli","startedAt":{{ms}},"statusUpdatedAt":{{ms}}}""");
            if (transcript is not null)
            {
                var project = Path.Combine(dir, "projects", "C--repo");
                Directory.CreateDirectory(project);
                File.WriteAllText(Path.Combine(project, Session + ".jsonl"), transcript, new UTF8Encoding(false));
            }
            check(Assert.Single(new SessionMonitor().Scan([account])));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); }
            catch (IOException) { }
        }
    }

    static string Stamp(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");

    [Fact]
    public void SinTurnDurationTerminaConLaUltimaRespuesta()
    {
        var now = DateTimeOffset.Now;
        var answered = now.AddMinutes(-5);
        var transcript =
            $$$"""{"type":"user","timestamp":"{{{Stamp(now.AddMinutes(-6))}}}","message":{"role":"user","content":[{"type":"text","text":"Revisa"}]}}""" + "\n" +
            $$$"""{"type":"assistant","timestamp":"{{{Stamp(answered)}}}","message":{"model":"claude-opus-5-5","content":[{"type":"text","text":"Listo."}]}}""" + "\n";

        // El proceso se abrió de nuevo ahora (statusUpdatedAt), pero lo último que hizo fue hace 5 minutos.
        WithSession(transcript, now, s =>
        {
            Assert.Equal(SessionState.Done, s.State);
            Assert.Null(s.TurnEndedAt);
            Assert.Equal(answered.ToUnixTimeMilliseconds(), s.EndedAt!.Value.ToUnixTimeMilliseconds());
        });
    }

    [Fact]
    public void RetomadaSinActividadRecienteQuedaInactiva()
    {
        var now = DateTimeOffset.Now;
        var transcript =
            $$$"""{"type":"assistant","timestamp":"{{{Stamp(now.AddHours(-3))}}}","message":{"model":"claude-opus-5-5","content":[{"type":"text","text":"Listo."}]}}""" + "\n";

        WithSession(transcript, now, s =>
        {
            Assert.Equal(SessionState.Idle, s.State);
            Assert.True(now - s.EndedAt!.Value > TimeSpan.FromHours(2));
        });
    }

    [Fact]
    public void SinConversacionNoTerminoNada()
    {
        WithSession(null, DateTimeOffset.Now, s => Assert.Equal(SessionState.Idle, s.State));
    }
}

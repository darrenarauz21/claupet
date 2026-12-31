using System.Text.Json.Nodes;

namespace Claupet.Tests;

/// <summary>Lo que un teléfono ve en Uso: los límites, sin decir de quién es la cuenta ni dónde está su carpeta.</summary>
public sealed class PhoneUsageTests
{
    static readonly DateTimeOffset Now = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
    static readonly Account Personal = new() { Label = "Personal", ConfigDir = Path.Combine("C:", "carpeta-secreta", ".claude") };
    static readonly Account Work = new() { Label = "Trabajo", ConfigDir = Path.Combine("C:", "carpeta-secreta", ".claude-trabajo") };

    static AgentSnapshot Agent(string kind, int today, params AgentLimit[] limits) =>
        new(new AgentAccount { Kind = kind, Label = kind, Folder = "f" }, kind, true, limits, [], today, 0, 0);

    static JsonObject Usage(UsageSnapshot personal, params AgentSnapshot[] agents) =>
        PhoneUsage.Of([Personal, Work], new Dictionary<string, UsageSnapshot> { [Personal.ConfigDir] = personal }, agents, Now);

    [Fact]
    public void LlevaLosLímitesDeCadaCuentaYDeLosAgentesQueSeUsan()
    {
        var usage = Usage(
            new UsageSnapshot
            {
                Limits = [new("session", "Sesión", 34.4, null, Now.AddMinutes(159).AddMilliseconds(-300)), new("weekly_scoped", "Semana · Opus", 130, null, null), new("otro", "Otro", -1, null, null)],
                Breakdown = [new("Opus 5.5", 64.6)],
            },
            Agent(Agents.Codex, 1, new AgentLimit("5 h", 22, Now.AddHours(1), 300), new AgentLimit("Semana", 80, Now.AddHours(-1), 10_080)),
            Agent(Agents.OpenCode, 2), Agent(Agents.Gemini, 0));

        var reset = Now.AddMinutes(159).ToUnixTimeSeconds();
        var hour = Now.AddHours(1).ToUnixTimeSeconds();
        var expected = JsonNode.Parse($$"""
            {"accounts":[
              {"id":"{{PhoneId.Of(Personal.ConfigDir)}}","name":"Personal","limits":[
                {"name":"Sesión","percent":34,"resets":{{reset}},"minutes":300},
                {"name":"Semana · Opus","percent":100,"minutes":10080,"one_model":true},
                {"name":"Otro","percent":0}],"models":[{"name":"Opus 5.5","percent":65}]},
              {"id":"{{PhoneId.Of(Work.ConfigDir)}}","name":"Trabajo","limits":[],"models":[]}],
             "agents":[
              {"agent":"codex","name":"Codex","limits":[{"name":"5 h","percent":22,"resets":{{hour}},"minutes":300}]},
              {"agent":"opencode","name":"OpenCode","limits":[]}]}
            """);
        Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(usage.ToJsonString())), usage.ToJsonString());
        Assert.DoesNotContain("secreta", usage.ToJsonString());
    }

    [Fact]
    public void UnReinicioQueSoloCambiaPorMilésimasNoEsUnaNovedad()
    {
        string With(double milliseconds) => Usage(new UsageSnapshot { Limits = [new("session", "Sesión", 34, null, Now.AddHours(2).AddMilliseconds(milliseconds))] }).ToJsonString();
        Assert.Equal(With(-400), With(350));
    }

    [Fact]
    public void ViajaConElEstado()
    {
        var bridge = new PhoneBridge((_, _, _, _) => { }, _ => { }, _ => { });
        Assert.Null(bridge.State()["usage"]);
        bridge.SetUsage(Usage(new UsageSnapshot()));
        Assert.Equal("Personal", (string)bridge.State()["usage"]!["accounts"]![0]!["name"]!);
        Assert.NotNull(bridge.State()["usage"]); // el estado se arma muchas veces
    }
}

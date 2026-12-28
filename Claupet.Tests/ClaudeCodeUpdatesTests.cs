using System.Text;

namespace Claupet.Tests;

/// <summary>«Mantener Claude Code al día»: cuándo lo actualiza, cuándo pregunta, cuándo espera y qué lee de su configuración.</summary>
public sealed class ClaudeCodeUpdatesTests
{
    static SemVersion V(string text) => SemVersion.Parse(text)!.Value;

    /// <summary>Un registro y un Claude Code de mentira: nada sale del equipo ni instala nada.</summary>
    sealed class Kit : IDisposable
    {
        readonly FakeHttpServer _server;
        public AppSettings Settings { get; } = new();
        public string Latest { get; set; } = "2.1.358";
        public string Stable { get; set; } = "2.1.352";
        public bool Offline { get; set; }
        public string? Claude { get; set; } = "claude.exe";
        public SemVersion? Installed { get; set; } = V("2.1.346");
        public ClaudeUpdateChoice Choice { get; set; } = new();
        public bool Busy { get; set; }
        public bool Works { get; set; } = true;
        public bool SaysOk { get; set; }
        public int Updated { get; private set; }
        public int ModelsRead { get; private set; }
        public List<string> Notices { get; } = [];
        public ClaudeCodeUpdates Updates { get; }

        public Kit()
        {
            _server = new FakeHttpServer((_, _, _, _) => Offline
                ? (500, "text/plain", [])
                : (200, "application/json", Encoding.UTF8.GetBytes($$"""{ "stable": "{{Stable}}", "latest": "{{Latest}}" }""")));
            Updates = new ClaudeCodeUpdates(Settings, () => { }, action => action(), _server.Url, () => Claude, (_, _) => Task.FromResult(Installed),
                () => Choice, _ => Busy, _ =>
                {
                    Updated++;
                    if (Works) Installed = V(Choice.Channel == "stable" ? Stable : Latest);
                    return Task.FromResult(Works || SaysOk);
                }, _ =>
                {
                    ModelsRead++;
                    return Task.CompletedTask;
                });
            Updates.Notify += (title, _) => Notices.Add(title);
        }

        public int Asked => _server.Requests.Count;

        public void Dispose()
        {
            Updates.Dispose();
            _server.Dispose();
        }
    }

    [Fact]
    public async Task SeActualizaLoDiceYLeeLosModelosNuevos()
    {
        using var kit = new Kit();
        Assert.True(kit.Settings.KeepClaudeUpdated);
        await kit.Updates.CheckAsync();
        Assert.Equal((1, 1), (kit.Updated, kit.ModelsRead));
        Assert.Equal([L.T("Claude Code se actualizó a la {0}", "2.1.358")], kit.Notices);
        Assert.NotNull(kit.Settings.ClaudeChecked);

        // Ya al día: ni actualiza ni avisa otra vez.
        await kit.Updates.CheckAsync();
        Assert.Equal((1, 1), (kit.Updated, kit.ModelsRead));
        Assert.Single(kit.Notices);
        Assert.Equal(L.T("Claude Code {0} es la versión más nueva", "2.1.358"), kit.Updates.Status);
    }

    [Fact]
    public async Task ConElAjusteApagadoNoBusca()
    {
        using var kit = new Kit();
        kit.Settings.KeepClaudeUpdated = false;
        await kit.Updates.CheckAsync(asked: true);
        Assert.Equal((0, 0), (kit.Asked, kit.Updated));
    }

    [Fact]
    public async Task EnElCanalEstableSiguePorEse()
    {
        using var kit = new Kit { Choice = new(Channel: "stable"), Installed = V("2.1.352") };
        await kit.Updates.CheckAsync();
        Assert.Equal(0, kit.Updated);
        Assert.Equal(L.T("Claude Code {0} es la versión más nueva", "2.1.352"), kit.Updates.Status);
    }

    [Fact]
    public async Task SiLaPersonaLasApagoAvisaUnaVezYEsperaElBoton()
    {
        using var kit = new Kit { Choice = new(Off: true) };
        await kit.Updates.CheckAsync();
        await kit.Updates.CheckAsync();
        Assert.Equal(0, kit.Updated);
        Assert.True(kit.Updates.Offered);
        Assert.Equal([L.T("Claude Code {0} está disponible", "2.1.358")], kit.Notices);

        await kit.Updates.CheckAsync(asked: true);
        Assert.Equal((1, 1), (kit.Updated, kit.ModelsRead));
        Assert.False(kit.Updates.Offered);
    }

    [Fact]
    public async Task ConLasActualizacionesBloqueadasNoBuscaNiOfrece()
    {
        using var kit = new Kit { Choice = new(Blocked: true) };
        await kit.Updates.CheckAsync(asked: true);
        Assert.Equal((0, 0), (kit.Asked, kit.Updated));
        Assert.False(kit.Updates.Offered);
        Assert.Empty(kit.Notices);
    }

    [Fact]
    public async Task ElDeNpmConSesionesAbiertasEspera()
    {
        using var kit = new Kit { Busy = true };
        await kit.Updates.CheckAsync();
        Assert.Equal(0, kit.Updated);
        Assert.Null(kit.Settings.ClaudeChecked); // lo de hoy sigue pendiente
        kit.Busy = false;
        await kit.Updates.CheckAsync();
        Assert.Equal(1, kit.Updated);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // el comando dice que sí, pero sigue la misma versión
    public async Task SiNoQuedaLaNuevaLoDiceUnaVez(bool saysOk)
    {
        using var kit = new Kit { Works = false, SaysOk = saysOk };
        await kit.Updates.CheckAsync();
        await kit.Updates.CheckAsync();
        Assert.Equal([L.T("No se pudo actualizar Claude Code a la {0}", "2.1.358")], kit.Notices);
        Assert.Equal(0, kit.ModelsRead);
        Assert.NotNull(kit.Settings.ClaudeChecked);
    }

    [Fact]
    public async Task SinConexionOSinClaudeCodeNoHaceNada()
    {
        using var kit = new Kit { Offline = true };
        await kit.Updates.CheckAsync();
        Assert.Null(kit.Settings.ClaudeChecked);
        kit.Claude = null;
        var asked = kit.Asked;
        await kit.Updates.CheckAsync();
        Assert.False(kit.Updates.Present);
        Assert.Equal(asked, kit.Asked);
        Assert.Equal(0, kit.Updated);
        Assert.Empty(kit.Notices);
    }

    [Theory]
    [InlineData(null, null, "latest", false, false)]
    [InlineData("""{ "autoUpdatesChannel": "stable" }""", null, "stable", false, false)]
    [InlineData("""{ "env": { "DISABLE_AUTOUPDATER": "1" } }""", null, "latest", true, false)]
    [InlineData("""{ "env": { "DISABLE_AUTOUPDATER": "0" } }""", null, "latest", false, false)]
    [InlineData("""{ "env": { "DISABLE_UPDATES": 1 } }""", null, "latest", false, true)]
    [InlineData(null, """{ "autoUpdates": false }""", "latest", true, false)]
    // Lo puso el instalador nativo, no la persona.
    [InlineData(null, """{ "autoUpdates": false, "autoUpdatesProtectedForNative": true }""", "latest", false, false)]
    [InlineData("roto", "[]", "latest", false, false)]
    public void LeeLoQueLaPersonaEligioEnClaudeCode(string? settings, string? profile, string channel, bool off, bool blocked)
    {
        using var dir = new TempDir();
        var (one, two) = (dir["settings.json"], dir["perfil.json"]);
        if (settings is not null) File.WriteAllText(one, settings);
        if (profile is not null) File.WriteAllText(two, profile);
        Assert.Equal(new ClaudeUpdateChoice(channel, off, blocked), ClaudeUpdateChoice.Read(one, two, _ => null));
    }

    [Fact]
    public void LaVariableDelEquipoTambienLasApaga()
    {
        using var dir = new TempDir();
        Assert.True(ClaudeUpdateChoice.Read(dir["no"], dir["no"], name => name == "DISABLE_AUTOUPDATER" ? "1" : null).Off);
    }

    [Fact]
    public void SacaLosModelosDeLoQueRespondeAlEmpezar()
    {
        const string output = """
            {"type":"system","subtype":"hook_started"}
            {"type":"control_response","response":{"subtype":"success","request_id":"1","response":{"models":[{"value":"default","resolvedModel":"claude-opus-5-6","displayName":"Default"},{"value":"opus","resolvedModel":"claude-opus-5-6","displayName":"Opus 5.6"}]}}}
            """;
        Assert.Equal([new ClaudeModel("opus", "claude-opus-5-6", "Opus 5.6")], ClaudeCodeUpdates.ModelsIn(output));
        Assert.Empty(ClaudeCodeUpdates.ModelsIn("control_response sin JSON\n"));
    }

    [Theory]
    [InlineData(@"C:\npm\node_modules\@anthropic-ai\claude-code\bin\claude.exe", true)]
    [InlineData(@"C:\Users\nombre\.local\bin\claude.exe", false)]
    public void SoloElDeNpmAbiertoHaceEsperar(string file, bool npm) => Assert.Equal(npm, ClaudeCodeUpdates.IsNpmFile(file));

    [Fact]
    public void ElBotonSaleSoloSiEsperaALaPersona()
    {
        static IReadOnlyList<SettingsRow> Rows(bool? keep, bool offered = false) =>
            SettingsPages.Build(new SettingsState { KeepClaudeUpdated = keep, ClaudeStatus = "en qué va", ClaudeOffered = offered }).Single(p => p.Id == "general").Rows;
        Assert.DoesNotContain(Rows(null), r => r.Key == "claude-updates");
        Assert.Contains(Rows(true), r => r is { Kind: RowKind.Switch, Key: "claude-updates", On: true });
        Assert.Contains(Rows(true), r => r is { Kind: RowKind.Note, Text: "en qué va" });
        Assert.Contains(Rows(true, offered: true), r => r is { Kind: RowKind.Link, Text: "en qué va", Key: "claude-update" });
        Assert.DoesNotContain(Rows(false, offered: true), r => r.Key == "claude-update");
    }
}

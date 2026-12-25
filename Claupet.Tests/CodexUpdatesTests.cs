using System.Text;

namespace Claupet.Tests;

/// <summary>«Mantener Codex al día»: cuándo lo actualiza npm, cuándo espera, cuándo solo avisa y qué comando corre.</summary>
public sealed class CodexUpdatesTests
{
    static SemVersion V(string text) => SemVersion.Parse(text)!.Value;

    /// <summary>Un npm y un Codex de mentira: nada sale del equipo ni instala nada.</summary>
    sealed class Kit : IDisposable
    {
        readonly FakeHttpServer _server;
        public AppSettings Settings { get; } = new() { KeepCodexUpdated = true };
        public string Latest { get; set; } = "0.180.0";
        public bool Offline { get; set; }
        public CodexInstall? Codex { get; set; } = new("codex.cmd", V("0.179.0"), "paquete", "prefijo");
        public bool Open { get; set; }
        public bool Works { get; set; } = true;
        public List<string> Installed { get; } = [];
        public List<string> Notices { get; } = [];
        public CodexUpdates Updates { get; }

        public Kit()
        {
            _server = new FakeHttpServer((_, _, _, _) => Offline
                ? (500, "text/plain", [])
                : (200, "application/json", Encoding.UTF8.GetBytes($$"""{ "name": "@openai/codex", "version": "{{Latest}}" }""")));
            Updates = new CodexUpdates(Settings, () => { }, action => action(), _server.Url, () => Codex, () => Open, (_, version) =>
            {
                Installed.Add(version.ToString());
                if (Works) Codex = Codex! with { Version = version };
                return Task.FromResult(Works);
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
    public async Task ApagadoDeEntradaYSinTocarNada()
    {
        Assert.False(new AppSettings().KeepCodexUpdated);
        using var kit = new Kit();
        kit.Settings.KeepCodexUpdated = false;
        await kit.Updates.CheckAsync();
        Assert.Equal(0, kit.Asked);
        Assert.Empty(kit.Installed);
    }

    [Fact]
    public async Task ElDeNpmSeActualizaYLoDice()
    {
        using var kit = new Kit();
        await kit.Updates.CheckAsync();
        Assert.Equal(["0.180.0"], kit.Installed);
        Assert.Equal([L.T("Codex se actualizó a la {0}", "0.180.0")], kit.Notices);
        Assert.NotNull(kit.Settings.CodexChecked);

        // Ya al día: ni instala ni avisa otra vez.
        await kit.Updates.CheckAsync();
        Assert.Single(kit.Installed);
        Assert.Single(kit.Notices);
        Assert.Equal(L.T("Codex {0} es la versión más nueva", "0.180.0"), kit.Updates.Status);
    }

    [Fact]
    public async Task ConUnaSesionAbiertaEsperaAQueSeCierre()
    {
        using var kit = new Kit { Open = true };
        await kit.Updates.CheckAsync();
        Assert.Empty(kit.Installed);
        Assert.Null(kit.Settings.CodexChecked); // lo de hoy sigue pendiente
        Assert.Equal(L.T("Codex {0} se instala cuando se cierren las sesiones de Codex", "0.180.0"), kit.Updates.Status);

        kit.Open = false;
        await kit.Updates.CheckAsync();
        Assert.Equal(["0.180.0"], kit.Installed);
        Assert.Equal(1, kit.Asked); // no volvió a preguntar a npm
    }

    [Fact]
    public async Task ElQueNoEsDeNpmSoloAvisaUnaVezPorVersion()
    {
        using var kit = new Kit { Codex = new("codex.exe", V("0.164.0-alpha.11.1")) };
        await kit.Updates.CheckAsync();
        await kit.Updates.CheckAsync();
        Assert.Empty(kit.Installed);
        Assert.Equal([L.T("Codex {0} está disponible", "0.180.0")], kit.Notices);
    }

    [Fact]
    public async Task SiFallaLoDiceUnaVezYQuedaParaManana()
    {
        using var kit = new Kit { Works = false };
        await kit.Updates.CheckAsync();
        await kit.Updates.CheckAsync();
        Assert.Equal([L.T("No se pudo actualizar Codex a la {0}", "0.180.0")], kit.Notices);
        Assert.NotNull(kit.Settings.CodexChecked);
    }

    [Fact]
    public async Task SinConexionOConUnaVersionDePruebaNoInstala()
    {
        using var kit = new Kit { Offline = true };
        await kit.Updates.CheckAsync();
        kit.Offline = false;
        kit.Latest = "0.181.0-alpha.1";
        await kit.Updates.CheckAsync();
        Assert.Empty(kit.Installed);
        Assert.Empty(kit.Notices);
        Assert.Null(kit.Settings.CodexChecked);
    }

    [Fact]
    public async Task SinCodexNoPregunta()
    {
        using var kit = new Kit { Codex = null };
        await kit.Updates.CheckAsync();
        Assert.False(kit.Updates.Present);
        Assert.Equal(0, kit.Asked);
    }

    [Fact]
    public void ReconoceElDeNpmPorSuCarpeta()
    {
        using var dir = new TempDir();
        dir.Write("node_modules/@openai/codex/package.json", """{ "name": "@openai/codex", "version": "0.179.0" }""");
        var npm = CodexInstall.Read(dir.Write("codex.cmd", ""));
        Assert.True(npm.FromNpm);
        Assert.Equal(V("0.179.0"), npm.Version);
        Assert.Equal(dir.Path, npm.Prefix);

        // Otro ejecutable en la misma carpeta no es el de npm; uno suelto, tampoco.
        Assert.False(CodexInstall.Read(dir.Write("codex.exe", "")).FromNpm);
        Assert.False(CodexInstall.Read(dir.Write("otra/codex.cmd", "")).FromNpm);
    }

    [Fact]
    public void LaCarpetaDeNpmNoVaEnLaLineaDeComandos()
    {
        var codex = new CodexInstall("codex.cmd", V("0.179.0"), "paquete", @"C:\Uno & otro\npm");
        var (_, args, environment) = CodexUpdates.InstallCommand(codex, V("0.180.0"));
        Assert.Contains("@openai/codex@0.180.0", args);
        Assert.DoesNotContain(args, a => a.Contains('&'));
        Assert.Equal(codex.Prefix, environment["npm_config_prefix"]);
    }

    [Theory]
    [InlineData(@"C:\Users\NOMBRE~1\npm\node_modules\@openai\codex\node_modules\@openai\codex-win32-x64\codex.exe", true)]
    [InlineData("/usr/local/lib/node_modules/@openai/codex-linux-x64/codex", true)]
    [InlineData(@"C:\Users\nombre\.vscode\extensions\openai.chatgpt-26.1\bin\windows-x86_64\codex.exe", false)]
    public void SoloUnCodexDeNpmAbiertoHaceEsperar(string file, bool npm) => Assert.Equal(npm, CodexUpdates.IsNpmFile(file));

    [Theory]
    [InlineData("codex-cli 0.179.0\n", "0.179.0")]
    [InlineData("codex-cli 0.164.0-alpha.11.1", "0.164.0-alpha.11.1")]
    [InlineData("nada", null)]
    public void LeeLaVersionQueDiceCodex(string output, string? version) => Assert.Equal(version, CodexUpdates.ReadVersion(output)?.ToString());

    [Fact]
    public void ElInterruptorSoloSeVeConCodex()
    {
        static IReadOnlyList<SettingsRow> Rows(bool? keep, string status = "") =>
            SettingsPages.Build(new SettingsState { KeepCodexUpdated = keep, CodexStatus = status }).Single(p => p.Id == "general").Rows;
        Assert.DoesNotContain(Rows(null), r => r.Key == "codex-updates");
        Assert.Contains(Rows(false), r => r is { Kind: RowKind.Switch, Key: "codex-updates", On: false });
        Assert.Contains(Rows(true, "en qué va"), r => r is { Kind: RowKind.Note, Text: "en qué va" });
    }
}

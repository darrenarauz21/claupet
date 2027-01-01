using System.Text.Json;

namespace Claupet.Tests;

/// <summary>Los temas en el teléfono: la galería, con qué se crea uno, cómo va y lo que se puede pedir.</summary>
[Collection("Assistant.External")]
public sealed class PhoneThemesTests : IDisposable
{
    const string Theme = """{ "name": "Otoño", "light": { "accent": "#B4602A" }, "dark": { "accent": "#E59A5C" } }""";
    static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_798_700_000);

    readonly TempDir _dir = new();
    readonly string _folder = CustomThemes.Folder;
    readonly Func<IReadOnlyList<string>> _installed = AgentAsk.Installed;
    readonly Func<AssistantRequest, CancellationToken, Task<AssistantResult>> _ask = CustomThemes.Ask;
    readonly AppSettings _settings = new();
    readonly List<PhoneWish> _wishes = [];
    int _cancelled;
    readonly PhoneThemes _themes;

    public PhoneThemesTests()
    {
        CustomThemes.Folder = _dir.Path;
        AgentAsk.Installed = () => [AgentKinds.Claude, AgentKinds.Gemini];
        _themes = new PhoneThemes(_settings, wish => { _wishes.Add(wish); _themes!.Begin(wish.Message, AgentKinds.Claude, Now); }, () => _cancelled++, CustomThemes.Delete);
    }

    public void Dispose()
    {
        (CustomThemes.Folder, AgentAsk.Installed, CustomThemes.Ask) = (_folder, _installed, _ask);
        _dir.Dispose();
    }

    static JsonElement Json(string text)
    {
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.Clone();
    }

    string Ask(string request) => _themes.Handle(Json(request));

    string Stage() => (string)_themes.Maker(null)["making"]!["stage"]!;

    [Fact]
    public void LaGaleríaLlevaCadaTemaComoSeExportaYElQueSeUsa()
    {
        var saved = CustomThemes.Save(CustomThemes.Parse(Theme)!);
        _settings.Palette = "oceano";

        var gallery = _themes.Gallery();
        Assert.Equal((null, "oceano"), ((string?)gallery["worn"], (string?)gallery["palette"]));
        _settings.CustomTheme = saved.Id;
        gallery = _themes.Gallery();
        Assert.Equal(saved.Id, (string?)gallery["worn"]);
        var theme = Assert.Single(gallery["themes"]!.AsArray())!;
        Assert.Equal((saved.Id, CustomThemes.ToJson(saved)), ((string?)theme["id"], (string?)theme["file"]));
    }

    [Fact]
    public async Task DiceConQuéSePuedeCrearYQueGastaUso()
    {
        (_settings.ThemeAgent, _settings.ThemeModel, _settings.ThemeQuality) = (AgentKinds.Gemini, "flash", "media");
        var before = _themes.Maker(null);
        Assert.All(before["agents"]!.AsArray(), a => Assert.Empty(a!["models"]!.AsArray()));

        await _themes.LoadModelsAsync();
        var maker = _themes.Maker(null);

        Assert.Equal(["claude", "gemini"], maker["agents"]!.AsArray().Select(a => (string)a!["id"]!));
        Assert.Equal(["", "flash"], maker["agents"]!.AsArray().Select(a => (string)a!["model"]!));
        Assert.Contains("flash", maker["agents"]![1]!["models"]!.AsArray().Select(m => (string)m!["id"]!));
        Assert.Equal(["rapida", "media", "alta"], maker["qualities"]!.AsArray().Select(q => (string)q!["id"]!));
        Assert.Equal(("gemini", "media", true), ((string)maker["agent"]!, (string)maker["quality"]!, (bool)maker["takes_usage"]!));
        Assert.Null(maker["making"]);
    }

    [Fact]
    public void ConElAsistenteDeUnaExtensiónNoHayAgenteQueElegir()
    {
        _themes.Begin(null, AgentKinds.Claude, Now);
        var maker = _themes.Maker("Otro");
        Assert.Empty(maker["agents"]!.AsArray());
        Assert.Empty(maker["qualities"]!.AsArray());
        Assert.Equal("Otro", (string?)maker["making"]!["agent_name"]);
    }

    [Fact]
    public void UnoALaVezYSeSabeCómoVaYCómoSalió()
    {
        Assert.Equal(PhoneReply.Done, Ask("""{"type":"create_theme","message":"m1","text":" otoño "}"""));
        Assert.Equal(new PhoneWish("m1", "otoño", new(null, null, "rapida")), Assert.Single(_wishes));
        Assert.Equal("""{"message":"m1","stage":"asking","agent_name":"Claude Code","since":1798700000,"telling":null,"theme":null}""",
            _themes.Maker(null)["making"]!.ToJsonString());
        Assert.Equal(PhoneReply.TooLate, Ask("""{"type":"create_theme","message":"m2","text":"mar"}"""));

        _themes.Ask(AgentKinds.Gemini, true);
        Assert.Equal(PhoneThemes.AskingAgain, Stage());
        _themes.End(new ThemeResult(CustomThemes.Parse(Theme)! with { Id = "otono" }, null, "con otro"));
        Assert.Equal("""{"message":"m1","stage":"done","agent_name":"Gemini CLI","since":1798700000,"telling":"con otro","theme":"otono"}""",
            _themes.Maker(null)["making"]!.ToJsonString());

        Assert.Equal(PhoneReply.Done, Ask("""{"type":"create_theme","message":"m3","text":"mar"}"""));
        _themes.End(new ThemeResult(null, "no se pudo"));
        Assert.Equal((PhoneThemes.Failed, "no se pudo"), (Stage(), (string?)_themes.Maker(null)["making"]!["telling"]));
        _themes.Ask(AgentKinds.Claude, false); // ya terminó
        Assert.Equal(PhoneThemes.Failed, Stage());
    }

    [Fact]
    public void SeCancelaSoloElQueSePidióDesdeUnTeléfono()
    {
        Assert.Equal(PhoneReply.TooLate, Ask("""{"type":"cancel_theme","message":"m1"}"""));
        _themes.Begin(null, AgentKinds.Claude, Now); // en el equipo
        Assert.Equal(PhoneReply.TooLate, Ask("""{"type":"cancel_theme","message":"m1"}"""));
        _themes.End(new ThemeResult(null, null));
        Ask("""{"type":"create_theme","message":"m1","text":"mar"}""");
        Assert.Equal(PhoneReply.Done, Ask("""{"type":"cancel_theme","message":"m1"}"""));
        Assert.Equal(1, _cancelled);
        _themes.End(new ThemeResult(null, null));
        Assert.Equal(PhoneThemes.Cancelled, Stage());
    }

    [Fact]
    public void LoQueNoEligeElTeléfonoVaComoEnAjustesYLoDesconocidoNo()
    {
        (_settings.ThemeAgent, _settings.ThemeModel, _settings.ThemeQuality) = (AgentKinds.Gemini, "flash", "media");
        ThemeChoice Chosen(string more)
        {
            Assert.Equal(PhoneReply.Done, Ask($$"""{"type":"create_theme","message":"m","text":"mar"{{more}}}"""));
            _themes.End(new ThemeResult(null, null));
            return _wishes[^1].Choice;
        }
        Assert.Equal(new(AgentKinds.Gemini, "flash", "media"), Chosen(""));
        Assert.Equal(new(AgentKinds.Gemini, "pro", "alta"), Chosen(""","model":"pro","quality":"alta" """));
        Assert.Equal(new(AgentKinds.Claude, null, "media"), Chosen(""","agent":"claude" """));
        Assert.Equal(AgentKinds.Gemini, _settings.ThemeAgent);

        var before = _wishes.Count;
        foreach (var bad in new[] { ""","agent":"codex" """, ""","model":"--yolo" """, ""","quality":"carísima" """ })
            Assert.Equal(PhoneReply.Failed, Ask($$"""{"type":"create_theme","message":"m","text":"mar"{{bad}}}"""));
        Assert.Equal(PhoneReply.NotSupported, Ask("""{"type":"create_theme","message":"m","text":"  "}"""));
        Assert.Equal(before, _wishes.Count);
    }

    [Fact]
    public void SeBorraMenosElQueUsaElEquipo()
    {
        var (used, other) = (CustomThemes.Save(CustomThemes.Parse(Theme)!), CustomThemes.Save(CustomThemes.Parse(Theme)!));
        _settings.CustomTheme = used.Id;

        Assert.Equal(PhoneReply.TooLate, Ask($$"""{"type":"delete_theme","theme":"{{used.Id}}"}"""));
        Assert.Equal(PhoneReply.Done, Ask($$"""{"type":"delete_theme","theme":"{{other.Id}}"}"""));
        Assert.Equal(PhoneReply.TooLate, Ask($$"""{"type":"delete_theme","theme":"{{other.Id}}"}"""));
        Assert.Equal(PhoneReply.TooLate, Ask("""{"type":"delete_theme","theme":"../../settings"}"""));
        Assert.Equal(used.Id, Assert.Single(CustomThemes.All()).Id);
    }

    [Fact]
    public async Task AlCrearloMandaLoElegidoYSeAvisaACadaPregunta()
    {
        var asked = new List<string?>();
        CustomThemes.Ask = (request, _) =>
        {
            asked.Add(request.Model);
            return Task.FromResult(new AssistantResult(asked.Count == 1 ? "perdón" : Theme, null, null, null, null));
        };
        var told = new List<(string, bool)>();

        var result = await CustomThemes.CreateAsync("otoño", _settings, default, new(AgentKinds.Claude, "haiku", "rapida"), (agent, again) => told.Add((agent, again)));

        Assert.Equal("Otoño", result.Theme!.Name);
        Assert.Equal(["haiku", "haiku"], asked);
        Assert.Equal([(AgentKinds.Claude, false), (AgentKinds.Claude, true)], told);
    }
}

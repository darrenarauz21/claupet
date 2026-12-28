using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Claupet.Tests;

/// <summary>
/// El contrato de la API del anfitrión: la guía (docs/extensiones/README.md) y la app dicen lo mismo (los métodos, sus
/// permisos y si son solo para extensiones), cada método tiene su manejador y pide su permiso, la extensión sabe qué sabe
/// hacer la app (capabilities) y «requires» dice qué falta antes de instalar. Si alguien suma un método a la app sin la
/// guía, o a la guía sin la app, una de estas pruebas falla.
/// </summary>
public sealed class ExtensionContratoTests
{
    static string Manifest(string permissions, string extra = "") => $$"""
        {
          "schema": 1,
          "id": "prueba.contrato",
          "name": "Contrato",
          "version": "1.0.0",
          "provides": ["skill"],
          "runtime": { "type": "process", "command": "bin/x.cmd" },
          "permissions": [{{permissions}}]{{extra}}
        }
        """;

    static readonly (string, byte[])[] Files = [("bin/x.cmd", TestKit.Utf8("@exit /b 0"))];

    /// <summary>Todos los permisos que Claupet hace cumplir, para probar que nada falta por el permiso.</summary>
    static string AllPermissions => string.Join(", ", HostMethods.All.Select(m => m.Permission).OfType<string>()
        .Append(ExtensionPermissions.SystemAudio).Distinct().Select(p => $"\"{p}\""));

    static JsonElement Params(string json) => JsonDocument.Parse(json).RootElement.Clone();

    static string Guide => Encoding.UTF8.GetString(Repo.File("docs/extensiones/README.md"));

    /// <summary>Las filas de la tabla de una sección («## 8.»), cada una partida por «|».</summary>
    static List<string[]> Rows(string section)
    {
        var text = Guide.Replace("\r\n", "\n");
        var start = text.IndexOf("\n## " + section, StringComparison.Ordinal);
        Assert.True(start >= 0, $"La guía no tiene la sección «{section}».");
        var end = text.IndexOf("\n## ", start + 4, StringComparison.Ordinal);
        return text[start..(end < 0 ? text.Length : end)].Split('\n')
            .Where(l => l.StartsWith("| `", StringComparison.Ordinal))
            .Select(l => l.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray())
            .ToList();
    }

    static IEnumerable<string> Code(string cell) => Regex.Matches(cell, "`([^`]+)`").Select(m => m.Groups[1].Value);

    [Fact]
    public void LaGuiaYLaAppTienenLosMismosMetodos()
    {
        var rows = Rows("8.").ToDictionary(r => Code(r[0]).First());
        var app = HostMethods.All.Select(m => m.Name).ToHashSet();
        Assert.True(app.SetEquals(rows.Keys),
            $"Solo en la app: {string.Join(", ", app.Except(rows.Keys))}. Solo en la guía: {string.Join(", ", rows.Keys.Except(app))}.");
        foreach (var method in HostMethods.All)
        {
            var row = rows[method.Name];
            var documented = Code(row[1]).ToHashSet();
            HashSet<string> expected = method.Name == "audio/subscribe" ? [ExtensionPermissions.Microphone, ExtensionPermissions.SystemAudio]
                : method.Permission is { } permission ? [permission] : [];
            Assert.True(expected.SetEquals(documented), $"{method.Name}: la guía dice «{row[1]}» y la app pide «{method.Permission ?? "—"}».");
            if (expected.Count == 0) Assert.Equal("—", row[1]);
            Assert.True(row[2] == (method.ExtensionOnly ? "No" : "Sí"), $"{method.Name}: la guía dice «API local: {row[2]}».");
        }
    }

    [Fact]
    public void LosPermisosDeLaGuiaSonLosQueSeComprueban()
    {
        var rows = Rows("5.").ToDictionary(r => Code(r[0]).First());
        foreach (var permission in HostMethods.All.Select(m => m.Permission).OfType<string>().Append(ExtensionPermissions.SystemAudio).Distinct())
        {
            Assert.True(rows.ContainsKey(permission), $"La guía no tiene el permiso «{permission}» en la sección 5.");
            var documented = Code(rows[permission][1]).Where(c => c.Contains('/')).ToHashSet();
            var expected = HostMethods.All.Where(m => m.Permission == permission && m.Name != "audio/subscribe").Select(m => m.Name).ToHashSet();
            if (permission is ExtensionPermissions.Microphone or ExtensionPermissions.SystemAudio) expected.Add("audio/subscribe");
            Assert.True(expected.SetEquals(documented),
                $"«{permission}»: la guía nombra {string.Join(", ", documented)} y la app, {string.Join(", ", expected)}.");
            Assert.True(ExtensionPermissions.IsValid(permission) && ExtensionPermissions.Enforced(permission));
        }
    }

    [Fact]
    public async Task CadaMetodoDeLaListaTieneSuManejador()
    {
        await using var f = new ManagerFixture();
        var ext = await f.InstallAsync(Manifest(AllPermissions), Files);
        f.Api.Audio.Clear();
        f.Api.Audio.AddRange(Enumerable.Repeat(new short[1600], 90)); // voice/listen termina enseguida: nadie habla
        var script = new HostCaller("api:script", "Script", HostMethods.All.Select(m => m.Permission).OfType<string>().ToList(), null);
        foreach (var method in HostMethods.All)
        {
            // Sin parámetros puede faltar algo (-32602) o no estar corriendo, pero nunca «método desconocido».
            try { await f.Manager.HandleAsync(ext, method.Name, Params("{}"), default); }
            catch (JsonRpcException ex) { Assert.True(ex.Code != JsonRpcException.MethodNotFound, $"{method.Name}: {ex.Message}"); }

            // Por la API local, lo que es solo para extensiones no existe; lo demás, sí.
            try
            {
                await f.Manager.HandleAsync(script, method.Name, Params("{}"), default);
                Assert.False(method.ExtensionOnly, $"{method.Name} es solo para extensiones y la API local lo atendió.");
            }
            catch (JsonRpcException ex)
            {
                Assert.True(method.ExtensionOnly == (ex.Code == JsonRpcException.MethodNotFound), $"{method.Name} por la API local: {ex.Message}");
            }
        }
        var unknown = await Assert.ThrowsAsync<JsonRpcException>(() => f.Manager.HandleAsync(ext, "voice/teletransportar", Params("{}"), default));
        Assert.Equal(JsonRpcException.MethodNotFound, unknown.Code);
    }

    [Fact]
    public async Task CadaMetodoPideSuPermiso()
    {
        await using var f = new ManagerFixture();
        var ext = await f.InstallAsync(Manifest(""), Files);
        foreach (var method in HostMethods.All.Where(m => m.Permission is not null))
        {
            var denied = await Assert.ThrowsAsync<JsonRpcException>(() => f.Manager.HandleAsync(ext, method.Name, Params("""{"text":"x"}"""), default));
            Assert.True(denied.Code == JsonRpcException.PermissionDenied, $"{method.Name}: {denied.Message}");
        }
        var system = await Assert.ThrowsAsync<JsonRpcException>(() => f.Manager.HandleAsync(ext, "audio/subscribe", Params("""{"source":"system"}"""), default));
        Assert.Contains(ExtensionPermissions.SystemAudio, system.Message);
    }

    [Fact]
    public async Task LaExtensionSabeQueSabeHacerLaApp()
    {
        await using var f = new ManagerFixture();
        var ext = await f.InstallAsync(Manifest("\"voice\""), Files);
        static string[] Methods(JsonNode capabilities) => capabilities["methods"]!.AsArray().Select(n => (string)n!).ToArray();

        var init = f.Manager.InitializeParams(ext);
        Assert.Equal(HostMethods.All.Select(m => m.Name), Methods(init["capabilities"]!));
        Assert.Equal(HostVoice.Languages, init["capabilities"]!["languages"]!.AsArray().Select(n => (string)n!));
        Assert.Equal(ExtensionManifest.EventNames, init["capabilities"]!["events"]!.AsArray().Select(n => (string)n!));

        var info = (await f.Manager.HandleAsync(ext, "host/info", Params("{}"), default))!;
        Assert.Equal(HostMethods.All.Select(m => m.Name), Methods(info["capabilities"]!));
        // Un programa de la API local solo ve lo que puede pedir.
        var script = new HostCaller("api:script", "Script", [], null);
        var local = (await f.Manager.HandleAsync(script, "host/info", Params("{}"), default))!;
        Assert.Equal(HostMethods.All.Where(m => !m.ExtensionOnly).Select(m => m.Name), Methods(local["capabilities"]!));
        Assert.DoesNotContain("audio/play", Methods(local["capabilities"]!));
    }

    // ── requires y versiones ────────────────────────────────────────────────────────────────

    [Fact]
    public void RequiresPideLosPermisosDeLoQueNecesita()
    {
        var (ok, errors) = ExtensionManifest.Parse(Manifest("\"voice\", \"audio:system\"", """, "requires": ["voice/speak", "audio/subscribe", "host/info"]"""));
        Assert.Empty(errors);
        Assert.Equal(["voice/speak", "audio/subscribe", "host/info"], ok!.Requires);

        var (none, missing) = ExtensionManifest.Parse(Manifest("", """, "requires": ["voice/listen"]"""));
        Assert.Null(none);
        Assert.Contains(missing, e => e.Contains("voice/listen") && e.Contains("microphone"));

        foreach (var bad in new[] { "\"Voz Alta\"", "\"voice/speak\", \"voice/speak\"", "3" })
        {
            var (_, wrong) = ExtensionManifest.Parse(Manifest("\"voice\"", $", \"requires\": [{bad}]"));
            Assert.NotEmpty(wrong);
        }
    }

    [Fact]
    public async Task LoQueEstaVersionNoTieneSeDiceAlInstalar()
    {
        // Un método que llegó después: el manifiesto se lee, pero no se instala y se dice qué falta.
        var (manifest, errors) = ExtensionManifest.Parse(Manifest("\"voice\"", """, "requires": ["voice/speak", "voice/teletransportar"]"""));
        Assert.Empty(errors);
        Assert.Equal(["voice/teletransportar"], HostMethods.Missing(manifest!.Requires));

        await using var f = new ManagerFixture();
        var folder = f.Dir["fuente"];
        Directory.CreateDirectory(Path.Combine(folder, "bin"));
        File.WriteAllText(Path.Combine(folder, "manifest.json"), Manifest("\"voice\"", """, "requires": ["voice/speak", "voice/teletransportar"]"""));
        File.WriteAllText(Path.Combine(folder, "bin", "x.cmd"), "@exit /b 0");
        var zip = TestKit.Package(f.Dir, folder);
        var problem = Assert.Throws<InvalidDataException>(() => f.Manager.Store.Prepare(zip));
        Assert.Contains("voice/teletransportar", problem.Message);
        Assert.DoesNotContain("voice/speak", problem.Message);
    }

    [Fact]
    public void HechaParaUnClaupetMasNuevoSeDiceAsi()
    {
        // Un permiso y un evento que esta versión no conoce: no «desconocidos», sino «necesita Claupet 99».
        var (manifest, errors) = ExtensionManifest.Parse(Manifest("\"teletransporte\"", """, "claupet": ">=99.0.0", "events": ["eclipse"]"""));
        Assert.Null(manifest);
        var only = Assert.Single(errors);
        Assert.Contains("99.0.0", only);

        // Sin pedir una versión más nueva, es un error del autor y se dice cuál.
        var (_, typo) = ExtensionManifest.Parse(Manifest("\"teletransporte\""));
        Assert.Contains(typo, e => e.Contains("teletransporte"));
    }

    // ── Las piezas nuevas ───────────────────────────────────────────────────────────────────

    /// <summary>Un WAV escrito a mano: canales, frecuencia y bits (format 3: flotante; 0xFFFE: extensible con PCM).</summary>
    static void Wav(string path, int channels, int rate, int bits, double seconds, int format = 1)
    {
        var frames = (int)(rate * seconds);
        var data = new MemoryStream();
        var w = new BinaryWriter(data);
        for (var i = 0; i < frames; i++)
            for (var c = 0; c < channels; c++)
            {
                var v = Math.Sin(i * 2 * Math.PI * 440 / rate) * 0.5;
                if (format == 3) w.Write((float)v);
                else if (bits == 8) w.Write((byte)(128 + v * 127));
                else if (bits == 16) w.Write((short)(v * 32767));
                else if (bits == 24) { var n = (int)(v * 8388607); w.Write((byte)n); w.Write((byte)(n >> 8)); w.Write((byte)(n >> 16)); }
                else w.Write((int)(v * int.MaxValue));
            }
        var extensible = format == 0xFFFE;
        using var file = new BinaryWriter(File.Create(path));
        file.Write("RIFF"u8); file.Write(0); file.Write("WAVE"u8);
        file.Write("LIST"u8); file.Write(4); file.Write("INFO"u8); // un trozo que hay que saltar
        file.Write("fmt "u8); file.Write(extensible ? 40 : 16); file.Write((short)format); file.Write((short)channels); file.Write(rate);
        file.Write(rate * channels * bits / 8); file.Write((short)(channels * bits / 8)); file.Write((short)bits);
        if (extensible) { file.Write((short)22); file.Write((short)bits); file.Write(0); file.Write((short)1); file.Write(new byte[14]); }
        file.Write("data"u8); file.Write((int)data.Length); file.Write(data.ToArray());
    }

    [Theory]
    [InlineData(1, 16000, 16, 1)]
    [InlineData(2, 44100, 16, 1)]
    [InlineData(2, 48000, 24, 1)]
    [InlineData(1, 22050, 8, 1)]
    [InlineData(2, 32000, 32, 1)]
    [InlineData(1, 44100, 32, 3)]
    [InlineData(2, 48000, 16, 0xFFFE)]
    public void ElWavSeLeeEnUnCanalA16kHzParaWhisper(int channels, int rate, int bits, int format)
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "tono.wav");
        Wav(path, channels, rate, bits, 0.5, format);
        var (samples, read) = HostVoice.ReadWav(path, 60);
        Assert.Equal(rate, read);
        Assert.Equal(rate / 2, samples.Length);
        Assert.InRange(samples.Max(), 0.45, 0.55); // el tono, a la mitad del volumen, en cualquier formato
        Assert.Equal(8000, HostVoice.ToPcm16k(samples, read).Length);
    }

    [Fact]
    public void UnWavQueNoSirveSeDiceAsi()
    {
        using var dir = new TempDir();
        var mp3 = Path.Combine(dir.Path, "cancion.wav");
        File.WriteAllBytes(mp3, [0x49, 0x44, 0x33, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
        Assert.Contains("no es un WAV", Assert.Throws<InvalidDataException>(() => HostVoice.ReadWav(mp3, 60)).Message);
        var largo = Path.Combine(dir.Path, "largo.wav");
        Wav(largo, 1, 8000, 16, 3);
        Assert.Throws<InvalidDataException>(() => HostVoice.ReadWav(largo, 2));
    }

    [Fact]
    public async Task VoiceStopCortaLoQueEstaDiciendoSoloEsaExtension()
    {
        await using var f = new ManagerFixture();
        var ext = await f.InstallAsync(Manifest("\"voice\""), Files);
        f.Api.SpeakMs = 60_000;
        var speaking = f.Manager.HandleAsync(ext, "voice/speak", Params("""{"text":"Un texto muy largo"}"""), default);
        while (f.Api.Spoken.Count == 0) await Task.Delay(10);

        // Otro (un token de la API local) no corta lo de la extensión.
        var other = new HostCaller("api:otro", "Otro", [ExtensionPermissions.Voice], null);
        Assert.False((bool)(await f.Manager.HandleAsync(other, "voice/stop", Params("{}"), default))!["stopped"]!);
        Assert.False(speaking.IsCompleted);

        Assert.True((bool)(await f.Manager.HandleAsync(ext, "voice/stop", Params("{}"), default))!["stopped"]!);
        Assert.Null(await speaking.WaitAsync(TimeSpan.FromSeconds(5))); // voice/speak responde enseguida, sin error
        Assert.False((bool)(await f.Manager.HandleAsync(ext, "voice/stop", Params("{}"), default))!["stopped"]!);
    }

    [Fact]
    public async Task AudioPlaySoloConArchivosDeSuCarpetaOElegidos()
    {
        await using var f = new ManagerFixture();
        var ext = await f.InstallAsync(Manifest("\"voice\""), Files);
        Directory.CreateDirectory(ext.DataFolder);
        Wav(Path.Combine(ext.DataFolder, "tono.wav"), 2, 44100, 16, 0.5);
        var played = (await f.Manager.HandleAsync(ext, "audio/play", Params("""{"path":"tono.wav"}"""), default))!;
        Assert.Equal(0.5, (double)played["seconds"]!);
        Assert.False((bool)played["stopped"]!);
        Assert.Equal([(22050, 44100)], f.Api.Played);

        // Fuera de su carpeta, no; hasta que la persona lo elige con files/pick.
        var outside = f.Dir["afuera.wav"];
        Wav(outside, 1, 16000, 16, 0.2);
        var denied = await Assert.ThrowsAsync<JsonRpcException>(() => f.Manager.HandleAsync(ext, "audio/play", Params(JsonSerializer.Serialize(new { path = outside })), default));
        Assert.Equal(JsonRpcException.PermissionDenied, denied.Code);
        var escape = await Assert.ThrowsAsync<JsonRpcException>(() => f.Manager.HandleAsync(ext, "audio/play", Params("""{"path":"..\\..\\afuera.wav"}"""), default));
        Assert.Equal(JsonRpcException.PermissionDenied, escape.Code);

        f.Api.Picked.Add(outside);
        var picked = (await f.Manager.HandleAsync(ext, "files/pick", Params("""{"title":"Un audio","filters":[{"name":"Audio","extensions":[".wav","*.WAV"]}]}"""), default))!;
        Assert.Equal([outside], picked["files"]!.AsArray().Select(n => (string)n!));
        Assert.Equal(["wav", "WAV"], f.Api.Filters.Single().Extensions);
        await f.Manager.HandleAsync(ext, "audio/play", Params(JsonSerializer.Serialize(new { path = outside })), default);
        Assert.Equal((3200, 16000), f.Api.Played[^1]);

        // Al detenerla, lo elegido deja de valer.
        await f.Manager.StopAsync(ext.Id);
        await Assert.ThrowsAsync<JsonRpcException>(() => f.Manager.HandleAsync(ext, "audio/play", Params(JsonSerializer.Serialize(new { path = outside })), default));
    }

    [Fact]
    public async Task AudioStopCortaLoQueSuena()
    {
        await using var f = new ManagerFixture();
        var ext = await f.InstallAsync(Manifest("\"voice\""), Files);
        Directory.CreateDirectory(ext.DataFolder);
        Wav(Path.Combine(ext.DataFolder, "largo.wav"), 1, 8000, 16, 1);
        f.Api.SpeakMs = 60_000;
        var playing = f.Manager.HandleAsync(ext, "audio/play", Params("""{"path":"largo.wav"}"""), default);
        while (f.Api.Played.Count == 0) await Task.Delay(10);
        Assert.True((bool)(await f.Manager.HandleAsync(ext, "audio/stop", Params("{}"), default))!["stopped"]!);
        var result = (await playing.WaitAsync(TimeSpan.FromSeconds(5)))!;
        Assert.True((bool)result["stopped"]!);
    }

    [Fact]
    public async Task VoiceTranscribePasaUnWavATexto()
    {
        await using var f = new ManagerFixture();
        var ext = await f.InstallAsync(Manifest(""), Files); // no pide permiso: el archivo ya es suyo
        Directory.CreateDirectory(ext.DataFolder);
        Wav(Path.Combine(ext.DataFolder, "dicho.wav"), 2, 48000, 16, 1);
        var heard = (await f.Manager.HandleAsync(ext, "voice/transcribe", Params("""{"path":"dicho.wav","language":"it"}"""), default))!;
        Assert.Equal("oído en it (16000 muestras)", (string?)heard["text"]);
        Assert.Equal(1.0, (double)heard["seconds"]!);
        var missing = await Assert.ThrowsAsync<JsonRpcException>(() => f.Manager.HandleAsync(ext, "voice/transcribe", Params("""{"path":"nada.wav"}"""), default));
        Assert.Equal(JsonRpcException.InvalidParams, missing.Code);
    }

    [Fact]
    public async Task IslandChooseDevuelveLoElegido()
    {
        await using var f = new ManagerFixture();
        var ext = await f.InstallAsync(Manifest("\"island\""), Files);
        f.Api.Choose = options => options[^1].Id;
        var plain = (await f.Manager.HandleAsync(ext, "island/choose", Params("""{"title":"¿Seguimos?","options":["Sí","No"]}"""), default))!;
        Assert.Equal("No", (string?)plain["choice"]);
        Assert.Equal("Sí", f.Api.Choices[^1].Primary);

        var ids = (await f.Manager.HandleAsync(ext, "island/choose",
            Params("""{"title":"Nivel","options":[{"id":"a1","label":"Principiante"},{"id":"b2","label":"Intermedio"}],"default":"b2"}"""), default))!;
        Assert.Equal("b2", (string?)ids["choice"]);
        Assert.Equal([("a1", "Principiante"), ("b2", "Intermedio")], f.Api.Choices[^1].Options);
        Assert.Equal("b2", f.Api.Choices[^1].Primary);

        f.Api.Choose = _ => null; // la descartó
        Assert.Null((await f.Manager.HandleAsync(ext, "island/choose", Params("""{"title":"x","options":["a"]}"""), default))!["choice"]);

        foreach (var bad in new[] { """{"title":"x","options":[]}""", """{"title":"x","options":["a","a"]}""",
                     """{"title":"x","options":["1","2","3","4","5","6","7"]}""", """{"options":["a"]}""", """{"title":"x","options":[{"label":""}]}""" })
        {
            var error = await Assert.ThrowsAsync<JsonRpcException>(() => f.Manager.HandleAsync(ext, "island/choose", Params(bad), default));
            Assert.Equal(JsonRpcException.InvalidParams, error.Code);
        }
    }

    [Fact]
    public async Task IslandChooseNoEsperaMasQueElPedido()
    {
        await using var f = new ManagerFixture();
        var ext = await f.InstallAsync(Manifest("\"island\""), Files);
        f.Api.Choose = null; // la persona no contesta
        using var cancel = new CancellationTokenSource(200);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            f.Manager.HandleAsync(ext, "island/choose", Params("""{"title":"x","options":["a","b"]}"""), cancel.Token).WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task IslandAskDevuelveLoEscrito()
    {
        await using var f = new ManagerFixture();
        var ext = await f.InstallAsync(Manifest("\"island\""), Files);
        Assert.Equal("lo escrito", (string?)(await f.Manager.HandleAsync(ext, "island/ask", Params("""{"title":"¿Su nombre?"}"""), default))!["text"]);
        f.Api.Typed = null;
        Assert.Null((await f.Manager.HandleAsync(ext, "island/ask", Params("""{"title":"¿Su nombre?"}"""), default))!["text"]);
        Assert.Equal(new AskField(), f.Api.AskedField);
    }

    [Fact]
    public async Task IslandAskPideAlgoSecretoYConOtrosBotones()
    {
        await using var f = new ManagerFixture();
        var ext = await f.InstallAsync(Manifest("\"island\""), Files);
        await f.Manager.HandleAsync(ext, "island/ask", Params("""{"title":"PIN","placeholder":"PIN","secret":true,"accept":" Permitir ","cancel":"No permitir"}"""), default);
        Assert.Equal(new AskField("PIN", Secret: true, Accept: "Permitir", Cancel: "No permitir"), f.Api.AskedField);

        await f.Manager.HandleAsync(ext, "island/ask", Params($$"""{"title":"PIN","secret":"true","accept":"{{new string('a', 40)}}","cancel":" "}"""), default);
        Assert.Equal(new AskField(Accept: new string('a', 30)), f.Api.AskedField);
    }

    [Fact]
    public async Task FilesPickDevuelveUnoSalvoQueSePidanVarios()
    {
        await using var f = new ManagerFixture();
        var ext = await f.InstallAsync(Manifest(""), Files);
        f.Api.Picked.AddRange([f.Dir["uno.txt"], f.Dir["dos.txt"]]);
        Assert.Single((await f.Manager.HandleAsync(ext, "files/pick", Params("{}"), default))!["files"]!.AsArray());
        Assert.Equal(2, (await f.Manager.HandleAsync(ext, "files/pick", Params("""{"multiple":true}"""), default))!["files"]!.AsArray().Count);
        var bad = await Assert.ThrowsAsync<JsonRpcException>(() => f.Manager.HandleAsync(ext, "files/pick", Params("""{"filters":[{"name":"Nada"}]}"""), default));
        Assert.Equal(JsonRpcException.InvalidParams, bad.Code);
    }

    [Fact]
    public async Task AssistantAskYVoiceVoices()
    {
        await using var f = new ManagerFixture();
        var ext = await f.InstallAsync(Manifest("\"assistant\", \"voice\""), Files);
        var answer = (await f.Manager.HandleAsync(ext, "assistant/ask", Params("""{"prompt":"¿Qué hora es?"}"""), default))!;
        Assert.Equal("respuesta a «¿Qué hora es?»", (string?)answer["text"]);
        Assert.Equal("local", (string?)answer["engine"]);

        var voices = (await f.Manager.HandleAsync(ext, "voice/voices", Params("{}"), default))!;
        Assert.Equal(["F1", "M1"], voices["voices"]!.AsArray().Select(v => (string)v!["id"]!));
        Assert.Equal("F1", (string?)voices["current"]);
        Assert.Equal(31, voices["languages"]!.AsArray().Count);
        Assert.True((bool)voices["synthesize"]!);
        Assert.False((bool)voices["listen"]!);
    }
}

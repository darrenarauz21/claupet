using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claupet.Tests;

/// <summary>
/// La voz para las extensiones: voice/listen (escucha hasta que la persona se calla y lo pasa a texto), voice/synthesize
/// (la voz de Claupet guardada como WAV en su carpeta) y el idioma de voice/speak, en los 31 de Supertonic 3.
/// </summary>
public sealed class ExtensionVozTests
{
    static string Manifest(string permissions) => $$"""
        {
          "schema": 1,
          "id": "prueba.voz",
          "name": { "es": "Voz", "en": "Voice" },
          "version": "1.0.0",
          "author": "Autor de prueba",
          "license": "MIT",
          "provides": ["skill"],
          "runtime": { "type": "process", "command": "bin/voz.cmd" },
          "commands": [ { "name": "voz", "description": "Habla" } ],
          "permissions": [{{permissions}}]
        }
        """;

    static JsonElement Params(string json) => JsonDocument.Parse(json).RootElement.Clone();

    static short[] Chunk(short level) => Enumerable.Repeat(level, 1600).ToArray();

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("fr", "fr")]
    [InlineData("pt-BR", "pt")]
    [InlineData("JA", "ja")]
    public void LosIdiomasSonLosDeLaVozDeClaupet(string? asked, string? expected) =>
        Assert.Equal(expected ?? L.Language, HostVoice.Language(asked));

    [Fact]
    public void UnIdiomaQueLaVozNoHablaNoSeAcepta()
    {
        Assert.Equal(31, HostVoice.Languages.Length);
        Assert.Throws<ArgumentException>(() => HostVoice.Language("xx"));
        Assert.Throws<ArgumentException>(() => HostVoice.Language("zh")); // chino: Supertonic 3 no lo trae
    }

    [Theory]
    [InlineData("guia-1", "guia-1")]
    [InlineData("../../Windows/evil", "Windowsevil")]
    [InlineData("C:\\temp\\x", "Ctempx")]
    [InlineData("  ", null)]
    [InlineData("...", null)]
    public void ElNombreDelArchivoNoSaleDeSuCarpeta(string name, string? expected) => Assert.Equal(expected, HostVoice.FileName(name));

    [Fact]
    public void SeEscuchaHastaQueLaPersonaSeCalla()
    {
        // Habla 3 trozos (300 ms) y se calla: a los 600 ms de silencio, termina.
        var buffer = new ListenBuffer(maxMs: 15000, silenceMs: 600);
        Assert.False(buffer.Add(Chunk(0)));
        foreach (var _ in Enumerable.Range(0, 3)) Assert.False(buffer.Add(Chunk(3000)));
        Assert.True(buffer.Spoke);
        for (var i = 0; i < 5; i++) Assert.False(buffer.Add(Chunk(0)));
        Assert.True(buffer.Add(Chunk(0)));
        Assert.Equal(1.0, buffer.Seconds);
        Assert.True(buffer.Add(Chunk(3000))); // lo que llega después no se suma
        Assert.Equal(16000, buffer.Pcm.Length);
    }

    [Fact]
    public void SinHablarOConUnGolpeSueltoNoEsVoz()
    {
        var buffer = new ListenBuffer(maxMs: 15000, silenceMs: 600, waitMs: 1000);
        buffer.Add(Chunk(3000)); // un golpe: no llega a 3 trozos
        for (var i = 0; i < 8; i++) buffer.Add(Chunk(0));
        Assert.True(buffer.Add(Chunk(0)));
        Assert.False(buffer.Spoke);

        var max = new ListenBuffer(maxMs: 500, silenceMs: 5000);
        for (var i = 0; i < 4; i++) Assert.False(max.Add(Chunk(3000)));
        Assert.True(max.Add(Chunk(3000))); // el máximo corta aunque siga hablando
    }

    [Fact]
    public async Task VoiceListenDevuelveLoDichoEnElIdiomaPedido()
    {
        await using var f = new ManagerFixture();
        var ext = await f.InstallAsync(Manifest("\"microphone\""), [("bin/voz.cmd", TestKit.Utf8("@exit /b 0"))]);
        f.Api.Audio.Clear();
        f.Api.Audio.AddRange([Chunk(3000), Chunk(3000), Chunk(3000), .. Enumerable.Repeat(Chunk(0), 4)]);
        var heard = (JsonObject)(await f.Manager.HandleAsync(ext, "voice/listen", Params("""{"language":"fr","silenceMs":300}"""), default))!;
        Assert.Equal("oído en fr (9600 muestras)", (string?)heard["text"]); // 3 trozos con voz y 3 callados (300 ms)
        Assert.Equal("fr", (string?)heard["language"]);

        // En silencio no se pasa nada a texto.
        f.Api.Audio.Clear();
        f.Api.Audio.AddRange(Enumerable.Repeat(Chunk(0), 90));
        var quiet = (JsonObject)(await f.Manager.HandleAsync(ext, "voice/listen", Params("{}"), default))!;
        Assert.Equal("", (string?)quiet["text"]);
    }

    [Fact]
    public async Task VoiceSynthesizeGuardaElWavEnSuCarpeta()
    {
        await using var f = new ManagerFixture();
        var ext = await f.InstallAsync(Manifest("\"voice\""), [("bin/voz.cmd", TestKit.Utf8("@exit /b 0"))]);
        var made = (JsonObject)(await f.Manager.HandleAsync(ext, "voice/synthesize",
            Params("""{"text":"Bienvenidos al museo","language":"es","name":"../../guia"}"""), default))!;
        var path = (string)made["path"]!;
        Assert.Equal(Path.Combine(ext.DataFolder, "audio", "guia.wav"), path);
        Assert.Equal(0.1, (double)made["seconds"]!);
        var wav = File.ReadAllBytes(path);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal(44100, BitConverter.ToInt32(wav, 24));
        Assert.Equal(44 + 4410 * 2, wav.Length);

        // Un idioma que la voz no habla: error de parámetros, sin archivo.
        var wrong = await Assert.ThrowsAsync<JsonRpcException>(() => f.Manager.HandleAsync(ext, "voice/synthesize", Params("""{"text":"hola","language":"xx"}"""), default));
        Assert.Equal(JsonRpcException.InvalidParams, wrong.Code);
    }

    [Fact]
    public async Task CadaMetodoPideSuPermisoYSonSoloParaExtensiones()
    {
        await using var f = new ManagerFixture();
        var ext = await f.InstallAsync(Manifest("\"pet\""), [("bin/voz.cmd", TestKit.Utf8("@exit /b 0"))]);
        foreach (var method in new[] { "voice/listen", "voice/synthesize", "voice/speak" })
        {
            var denied = await Assert.ThrowsAsync<JsonRpcException>(() => f.Manager.HandleAsync(ext, method, Params("""{"text":"hola"}"""), default));
            Assert.Equal(JsonRpcException.PermissionDenied, denied.Code);
        }
        // Un programa con un token de la API local no tiene carpeta ni canal: no puede escuchar ni guardar audio.
        var script = new HostCaller("token", "Script", [ExtensionPermissions.Microphone, ExtensionPermissions.Voice], null);
        var local = await Assert.ThrowsAsync<JsonRpcException>(() => f.Manager.HandleAsync(script, "voice/listen", Params("{}"), default));
        Assert.Equal(JsonRpcException.MethodNotFound, local.Code);
    }

    [Fact]
    public async Task VoiceSpeakHablaEnElIdiomaPedido()
    {
        await using var f = new ManagerFixture();
        var ext = await f.InstallAsync(Manifest("\"voice\""), [("bin/voz.cmd", TestKit.Utf8("@exit /b 0"))]);
        await f.Manager.HandleAsync(ext, "voice/speak", Params("""{"text":"Guten Tag","language":"de"}"""), default);
        await f.Manager.HandleAsync(ext, "voice/speak", Params("""{"text":"Hola"}"""), default);
        Assert.Equal([("Guten Tag", "de"), ("Hola", L.Language)], f.Api.Spoken);
    }
}

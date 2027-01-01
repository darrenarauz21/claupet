using System.Text.Json;
using System.Text.Json.Nodes;

namespace Claupet;

/// <summary>Un teléfono vinculado.</summary>
sealed record PairedPhone(string Id, string Name, DateTimeOffset Since);

/// <summary>El código que se muestra para vincular. Sus 8 cifras llegan aparte (CodeDigits), si hay servidor.</summary>
sealed record PairingCode(long Code, string Qr);

/// <summary>Un teléfono que leyó el código: la persona compara las cuatro palabras y decide.</summary>
sealed record PhoneCandidate(long Code, string Id, string Name, IReadOnlyList<string> Words);

/// <summary>
/// Claupet del lado de claupet-link, el programa que habla con los teléfonos (en Rust, en su propio repositorio): corre
/// aparte, así que si falla Claupet sigue. Se le habla por JSON-RPC, como a una extensión. Mientras corre, los teléfonos
/// ven a Claupet abierto; al detenerlo se les avisa que se cerró. Los avisos llegan en otro hilo.
/// </summary>
sealed class PhoneLink : IAsyncDisposable
{
    /// <summary>
    /// Dónde escucha. Sin servidor de encuentro, solo este equipo: un teléfono no sabría dónde encontrarlo, y abrirlo a la
    /// red hace que Windows pregunte por el firewall.
    /// </summary>
    const string Nearby = "127.0.0.1:0", Everywhere = "0.0.0.0:0";

    readonly IExtensionChannel _channel;

    /// <summary>Un teléfono leyó el código.</summary>
    public event Action<PhoneCandidate>? Candidate;
    /// <summary>Ese código ya no sirve y ningún teléfono llegó con él.</summary>
    public event Action<long>? CodeGone;
    /// <summary>Ese código también se puede escribir: el servidor ya sabe de qué equipo son sus 8 cifras.</summary>
    public event Action<long, string>? CodeDigits;
    public event Action? PhonesChanged;
    /// <summary>Las sesiones que mira algún teléfono ahora: solo de ellas se publica lo que se dice (PublishTalkAsync).</summary>
    public event Action<IReadOnlyList<string>>? Watched;
    /// <summary>Lo mismo con los planes o los canvas (PhoneSheet.Plan o Canvas): se publican enteros con PublishSheetAsync.</summary>
    public event Action<string, IReadOnlyList<string>>? SheetsWatched;
    /// <summary>Algún teléfono mira la galería de temas, o con qué se crean (PublishGalleryAsync y PublishMakerAsync).</summary>
    public event Action<bool>? GalleryWatched, MakerWatched;
    /// <summary>El programa terminó sin que se le pidiera, con el motivo.</summary>
    public event Action<string>? Stopped;

    /// <summary>open recibe lo que atiende las peticiones y los avisos del programa, y lo arranca.</summary>
    internal PhoneLink(Func<string, JsonElement, IReadOnlyList<PhoneFile>?, Task<string>> asked, Func<JsonRpcConnection.RequestHandler, Action<string, JsonElement>, IExtensionChannel> open)
    {
        _channel = open(async (method, parameters, _) =>
        {
            if (method != "phone.request" || Json.Str(parameters, "phone") is not { } phone || !parameters.TryGetProperty("request", out var request))
                throw new JsonRpcException(JsonRpcException.MethodNotFound, method);
            return JsonValue.Create(await asked(phone, request, PhoneFiles.Read(parameters)));
        }, Told);
        _channel.Stopped += reason => Stopped?.Invoke(reason);
    }

    internal static IReadOnlyList<string> Arguments(string folder, string? server)
    {
        string[] always = [Path.Combine(folder, "vinculos"), Environment.MachineName];
        return server is null ? [.. always, Nearby] : [.. always, Everywhere, server];
    }

    /// <summary>asked atiende lo que pide un teléfono (su id, el pedido y lo que adjuntó) y dice qué pasó (PhoneReply).</summary>
    public static PhoneLink Start(string program, Func<string, JsonElement, IReadOnlyList<PhoneFile>?, Task<string>> asked)
    {
        var folder = DataFolder.In("telefonos");
        return new PhoneLink(asked, (handler, told) => ExtensionProcess.Start(program,
            Arguments(folder, PhoneProgram.Server), folder, new ExtensionLog(folder),
            new Dictionary<string, string>(), handler, told));
    }

    void Told(string method, JsonElement p)
    {
        switch (method)
        {
            case "candidate" when Number(p, "code") is { } code && Json.Str(p, "id") is { } id && Ids(p, "words") is { } words:
                Candidate?.Invoke(new PhoneCandidate(code, id, Json.Str(p, "name") ?? "", words));
                break;
            case "code.digits" when Number(p, "code") is { } typed && Json.Str(p, "digits") is { Length: 8 } digits: CodeDigits?.Invoke(typed, digits); break;
            case "code.gone" when Number(p, "code") is { } gone: CodeGone?.Invoke(gone); break;
            case "phones.changed": PhonesChanged?.Invoke(); break;
            case "sessions.watched" when Ids(p, "sessions") is { } sessions: Watched?.Invoke(sessions); break;
            case "plans.watched" when Ids(p, "plans") is { } plans: SheetsWatched?.Invoke(PhoneSheet.Plan, plans); break;
            case "canvases.watched" when Ids(p, "canvases") is { } canvases: SheetsWatched?.Invoke(PhoneSheet.Canvas, canvases); break;
            case "gallery.watched" when Ids(p, "gallery") is { } gallery: GalleryWatched?.Invoke(gallery.Count > 0); break;
            case "maker.watched" when Ids(p, "maker") is { } maker: MakerWatched?.Invoke(maker.Count > 0); break;
        }
    }

    /// <summary>Una lista de textos; null si no lo es: con algo que no es un texto, el aviso se ignora entero.</summary>
    static IReadOnlyList<string>? Ids(JsonElement p, string name)
    {
        if (p.ValueKind != JsonValueKind.Object || !p.TryGetProperty(name, out var ids) || ids.ValueKind != JsonValueKind.Array
            || ids.EnumerateArray().Any(i => i.ValueKind != JsonValueKind.String)) return null;
        try { return [.. ids.EnumerateArray().Select(i => i.GetString()!)]; }
        catch (InvalidOperationException) { return null; } // no es Unicode válido
    }

    static long? Number(JsonElement p, string name) =>
        p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : null;

    Task<JsonElement> CallAsync(string method, JsonObject? parameters = null, TimeSpan? timeout = null) =>
        _channel.CallAsync(method, parameters, CancellationToken.None, timeout: timeout ?? TimeSpan.FromSeconds(10));

    public Task PublishAsync(JsonObject state) => CallAsync("state.publish", state);

    /// <summary>Lo último que se dijo en una sesión, entero (PhoneTalk): claupet-link manda solo lo que cambió.</summary>
    public Task PublishTalkAsync(string session, JsonObject talk)
    {
        talk["session"] = session;
        return CallAsync("talk.publish", talk);
    }

    /// <summary>Un plan o un canvas (PhoneSheet) que mira algún teléfono, entero.</summary>
    public Task PublishSheetAsync(string kind, string id, JsonObject sheet)
    {
        sheet["id"] = id;
        return CallAsync(kind + ".publish", sheet);
    }

    /// <summary>Todos los temas del equipo (PhoneThemes.Gallery).</summary>
    public Task PublishGalleryAsync(JsonObject gallery) => CallAsync("gallery.publish", gallery);

    /// <summary>Con qué se crea un tema y cómo va el último (PhoneThemes.Maker).</summary>
    public Task PublishMakerAsync(JsonObject maker) => CallAsync("maker.publish", maker);

    public async Task<PairingCode> ShowCodeAsync(TimeSpan life)
    {
        var shown = await CallAsync("code.show", new JsonObject { ["seconds"] = (long)life.TotalSeconds });
        return new PairingCode(shown.GetProperty("code").GetInt64(), shown.GetProperty("qr").GetString()!);
    }

    public Task HideCodeAsync() => CallAsync("code.hide");

    /// <summary>Las palabras coinciden. Espera a que la persona acepte también en el teléfono; lanza si no se vinculó.</summary>
    public Task AcceptAsync() => CallAsync("candidate.accept", timeout: TimeSpan.FromMinutes(3));

    /// <summary>No se vincula. También después de AcceptAsync, mientras el teléfono no acepte.</summary>
    public Task RefuseAsync() => CallAsync("candidate.refuse");

    public async Task<IReadOnlyList<PairedPhone>> PhonesAsync() =>
        [.. (await CallAsync("phones.list")).EnumerateArray().Select(p => new PairedPhone(
            p.GetProperty("id").GetString()!, p.GetProperty("name").GetString()!, DateTimeOffset.FromUnixTimeSeconds(p.GetProperty("since").GetInt64())))];

    /// <summary>Lo saca de la lista y corta su conexión.</summary>
    public Task RemoveAsync(string phone) => CallAsync("phones.remove", new JsonObject { ["id"] = phone });

    public ValueTask DisposeAsync() => _channel.DisposeAsync();
}

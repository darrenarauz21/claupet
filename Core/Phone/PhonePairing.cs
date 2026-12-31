namespace Claupet;

/// <summary>Los pasos de Ajustes › Teléfonos, en orden, y las formas en que puede no salir.</summary>
static class PhoneStep
{
    public const string Idle = "idle", Preparing = "preparing", Code = "code", Words = "words", Waiting = "waiting", Paired = "paired",
        Expired = "expired", Mismatch = "mismatch", Failed = "failed", Error = "error";
}

/// <summary>Un teléfono de la lista, con la fecha ya dicha («Vinculado hoy»).</summary>
sealed record PhoneRow(string Id, string Name, string Since);

/// <summary>
/// Lo que muestra Ajustes › Teléfonos. Qr y Until (cuándo vence, en milisegundos Unix) van con el código a la vista, y Digits si se puede escribir;
/// Name y Words, con el teléfono que llegó. New: el que se acaba de vincular, que se destaca en la lista. Unsaved: el que se
/// quitó sin que quedara guardado.
/// </summary>
sealed record PhonesView(string Step, IReadOnlyList<PhoneRow> Phones, string? Qr = null, string? Digits = null, long Until = 0,
    string? Name = null, IReadOnlyList<string>? Words = null, string? New = null, PhoneRow? Unsaved = null);

/// <summary>
/// Vincular un teléfono y la lista de los que hay. link da claupet-link ya corriendo (null: no se pudo); changed avisa de
/// cada cambio, y va antes de usar link para que quien la da lo arranque. Lo que contesta tarde, de un código que ya se
/// ocultó o se reemplazó, no cuenta. Corre en el hilo de la interfaz de la bandeja.
/// </summary>
sealed class PhonePairing(Func<PhoneLink?> link, Action changed, Func<DateTimeOffset> now)
{
    /// <summary>Lo que sirve un código.</summary>
    internal static readonly TimeSpan Life = TimeSpan.FromMinutes(2);

    PairingCode? _code;
    string? _digits;
    DateTimeOffset _until;
    PhoneCandidate? _candidate;
    string? _new;
    /// <summary>Cuál es el intento de ahora: cambia al mostrar otro código y al cancelar.</summary>
    int _attempt;

    public string Step { get; private set; } = PhoneStep.Idle;

    /// <summary>Hay un intento en curso: claupet-link tiene que correr aunque todavía no haya teléfonos.</summary>
    public bool Active => Step is PhoneStep.Preparing or PhoneStep.Code or PhoneStep.Words or PhoneStep.Waiting;

    /// <summary>Los vinculados; null hasta que claupet-link los diga.</summary>
    public IReadOnlyList<PairedPhone>? Phones { get; private set; }

    /// <summary>
    /// El que se quitó sin que quedara guardado: podría volver al reiniciar. Se dice en Ajustes hasta que se logre.
    /// </summary>
    public PhoneRow? Unsaved { get; private set; }

    public PhonesView View()
    {
        var code = Step == PhoneStep.Code ? _code : null;
        var candidate = Step is PhoneStep.Words or PhoneStep.Waiting or PhoneStep.Paired ? _candidate : null;
        return new PhonesView(Step, [.. (Phones ?? []).Select(p => new PhoneRow(p.Id, p.Name, SinceText(p.Since)))], code?.Qr, code is null ? null : _digits,
            code is null ? 0 : _until.ToUnixTimeMilliseconds(), candidate?.Name, candidate?.Words, Step == PhoneStep.Paired ? _new : null, Unsaved);
    }

    string SinceText(DateTimeOffset since)
    {
        var (day, today) = (since.LocalDateTime, now().LocalDateTime);
        return day.Date == today.Date ? L.T("Vinculado hoy")
            : day.Year == today.Year ? L.T("Vinculado el {0:M}", day)
            : L.T("Vinculado el {0:d}", day);
    }

    void Go(string step)
    {
        Step = step;
        changed();
    }

    /// <summary>Muestra un código nuevo; el de antes, si había, deja de servir.</summary>
    public async Task ShowAsync()
    {
        var attempt = ++_attempt;
        (_code, _digits, _candidate, _new) = (null, null, null, null);
        Go(PhoneStep.Preparing);
        try
        {
            if (link() is not { } running) throw new IOException("claupet-link");
            var code = await running.ShowCodeAsync(Life);
            if (attempt != _attempt) return;
            _code = code;
            _until = now() + Life;
            Go(PhoneStep.Code);
        }
        catch (Exception ex) when (Broken(ex))
        {
            ErrorLog.Write(ex);
            if (attempt == _attempt) Go(PhoneStep.Error);
        }
    }

    /// <summary>
    /// Oculta el código, cancela o cierra el resultado, según el paso. Si la persona ya había aceptado aquí, se retira ese
    /// sí: el teléfono queda fuera aunque acepte después.
    /// </summary>
    public Task HideAsync() => EndAsync(PhoneStep.Idle);

    /// <summary>Las palabras no son las mismas: no se vincula.</summary>
    public Task RejectAsync() => Step == PhoneStep.Words ? EndAsync(PhoneStep.Mismatch) : Task.CompletedTask;

    async Task EndAsync(string step)
    {
        var (before, running) = (Step, Active ? link() : null);
        _attempt++;
        // El pedido sale antes de avisar: al quedar sin intento, claupet-link puede detenerse.
        var told = running is null ? Task.CompletedTask : before is PhoneStep.Words or PhoneStep.Waiting ? running.RefuseAsync() : running.HideCodeAsync();
        Go(step);
        try { await told; }
        catch (Exception ex) when (Broken(ex)) { } // ya no corre: el código tampoco sirve
    }

    /// <summary>Las palabras coinciden: queda esperar a que acepte también en el teléfono.</summary>
    public async Task AcceptAsync()
    {
        if (Step != PhoneStep.Words || _candidate is not { } candidate || link() is not { } running) return;
        var attempt = _attempt;
        Go(PhoneStep.Waiting);
        try
        {
            await running.AcceptAsync();
            if (attempt != _attempt)
            {
                // Se canceló justo cuando quedaba vinculado: vale lo último que dijo la persona.
                await RemoveAsync(candidate.Id, candidate.Name);
                return;
            }
            _new = candidate.Id;
            Step = PhoneStep.Paired;
            await RefreshAsync();
        }
        catch (Exception ex) when (Broken(ex))
        {
            if (attempt == _attempt) Go(PhoneStep.Failed);
        }
    }

    /// <summary>Quita un teléfono. name: cómo se llama, si aún no está en la lista.</summary>
    public async Task RemoveAsync(string phone, string? name = null)
    {
        name ??= Phones?.FirstOrDefault(p => p.Id == phone)?.Name ?? (Unsaved?.Id == phone ? Unsaved.Name : phone);
        try
        {
            if (link() is not { } running) throw new IOException("claupet-link");
            await running.RemoveAsync(phone);
            if (Unsaved?.Id == phone) Unsaved = null;
        }
        catch (Exception ex) when (Broken(ex))
        {
            ErrorLog.Write(ex);
            Unsaved = new PhoneRow(phone, name, "");
        }
        await RefreshAsync();
    }

    /// <summary>Un teléfono leyó el código.</summary>
    public void Arrived(PhoneCandidate candidate)
    {
        if (Step != PhoneStep.Code || candidate.Code != _code?.Code) return;
        _candidate = candidate;
        Go(PhoneStep.Words);
    }

    /// <summary>El código a la vista también se puede escribir.</summary>
    public void Typed(long code, string digits)
    {
        if (Step != PhoneStep.Code || code != _code?.Code) return;
        _digits = digits;
        changed();
    }

    /// <summary>Ese código venció.</summary>
    public void Gone(long code)
    {
        if (Step == PhoneStep.Code && code == _code?.Code) Go(PhoneStep.Expired);
    }

    /// <summary>claupet-link se cayó: lo que estaba en curso no puede seguir.</summary>
    public void Lost()
    {
        if (!Active) return;
        _attempt++;
        Go(PhoneStep.Error);
    }

    /// <summary>La Console se cerró: nadie está mirando el código.</summary>
    public void Reset()
    {
        _attempt++;
        Step = PhoneStep.Idle;
    }

    /// <summary>Lee la lista de vinculados. Si no se puede, queda la que había y devuelve false.</summary>
    public async Task<bool> RefreshAsync()
    {
        var read = false;
        try
        {
            if (link() is { } running)
            {
                Phones = await running.PhonesAsync();
                read = true;
            }
        }
        catch (Exception ex) when (Broken(ex)) { ErrorLog.Write(ex); }
        changed();
        return read;
    }

    /// <summary>claupet-link no contestó, contestó con un error o algo que no se entiende.</summary>
    static bool Broken(Exception ex) => ex is JsonRpcException or IOException or OperationCanceledException or KeyNotFoundException or InvalidOperationException or FormatException;
}

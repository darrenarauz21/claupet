namespace Claupet.Tests;

/// <summary>En un cambio de código se marca, dentro de cada línea, solo lo que cambió.</summary>
public sealed class TerminalDiffTests
{
    [Fact]
    public void SeMarcaSoloLoQueCambioDentroDeLaLinea()
    {
        string[] diff =
        [
            "     static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);",
            "-    const int MaxPages = 10;",
            "+    const int MaxPages = 25;",
            "-        if (kind == AgentKinds.Claude) return [];",
            "+        if (kind == AgentKinds.Claude || !HasSessions(kind)) return [];",
            "+        start.Environment[\"NO_BROWSER\"] = \"true\";",
        ];
        var spans = TerminalPane.DiffSpans(diff);
        string Marked(int line) => diff[line].Substring(spans[line].Start, spans[line].Length);

        Assert.Equal("10", Marked(1));
        Assert.Equal("25", Marked(2));
        // Solo se sumó texto: la quitada no marca nada y la sumada marca lo nuevo.
        Assert.False(spans.ContainsKey(3));
        Assert.Equal(" || !HasSessions(kind)", Marked(4));
        // Sin pareja (una sumada de más) y las que siguen igual: nada.
        Assert.False(spans.ContainsKey(5));
        Assert.False(spans.ContainsKey(0));
    }

    [Fact]
    public void DosLineasDistintasDelTodoNoMarcanNada()
    {
        var spans = TerminalPane.DiffSpans(["-    return cache.Get(key);", "+    throw new NotSupportedException();"]);
        Assert.Empty(spans);
    }
}

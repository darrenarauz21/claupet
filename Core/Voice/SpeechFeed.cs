using System.Text;

namespace Claupet;

/// <summary>
/// La respuesta de Claude mientras llega, cortada en frases enteras para que la voz empiece antes de que termine. Una
/// frase sale cuando termina en «.», «!», «?», «…» (o sus formas en japonés y chino) seguida de un espacio, o en un salto
/// de línea, y tiene al menos MinLength letras: «3.5» o «p. m.» no la cortan. Si la respuesta empieza con una marca
/// («[TAREA]», «[ACCION]») no se lee mientras llega (Off): eso lo resuelve la app al terminar. Tampoco se lee el
/// código entre ```.
/// </summary>
sealed class SpeechFeed
{
    /// <summary>Lo mínimo de una frase: lo más corto se junta con lo que sigue.</summary>
    public const int MinLength = 24;

    readonly StringBuilder _pending = new();
    bool _started, _inCode;

    /// <summary>La respuesta trae una marca: no se lee mientras llega.</summary>
    public bool Off { get; private set; }

    /// <summary>Ya salió alguna frase.</summary>
    public bool Spoke { get; private set; }

    /// <summary>Suma un pedazo y devuelve las frases que quedaron completas.</summary>
    public IReadOnlyList<string> Push(string piece)
    {
        if (Off) return [];
        _pending.Append(piece);
        if (!_started)
        {
            var start = _pending.ToString().TrimStart();
            if (start.Length == 0) return [];
            if (start[0] == '[')
            {
                Off = true;
                _pending.Clear();
                return [];
            }
            _started = true;
        }
        return Take(final: false);
    }

    /// <summary>Lo que queda al terminar la respuesta.</summary>
    public IReadOnlyList<string> Flush() => Off ? [] : Take(final: true);

    List<string> Take(bool final)
    {
        var sentences = new List<string>();
        var text = _pending.ToString();
        var from = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '`' && i + 2 < text.Length && text[i + 1] == '`' && text[i + 2] == '`')
            {
                Cut(text, from, i, sentences);
                _inCode = !_inCode;
                i += 2;
                from = i + 1;
                continue;
            }
            if (_inCode) continue;
            var end = text[i] is '\n' || (IsStop(text[i]) && (i + 1 < text.Length ? char.IsWhiteSpace(text[i + 1]) : false))
                || text[i] is '。' or '！' or '？';
            if (end && Letters(text, from, i + 1) >= MinLength)
            {
                Cut(text, from, i + 1, sentences);
                from = i + 1;
            }
        }
        if (_inCode) from = text.Length; // el código no se lee: lo que llegó hasta ahora de él se descarta
        else if (final)
        {
            Cut(text, from, text.Length, sentences);
            from = text.Length;
        }
        _pending.Remove(0, from);
        return sentences;
    }

    void Cut(string text, int from, int to, List<string> sentences)
    {
        if (_inCode || to <= from) return;
        var sentence = text[from..to].Trim();
        if (Letters(sentence, 0, sentence.Length) == 0) return;
        sentences.Add(sentence);
        Spoke = true;
    }

    static bool IsStop(char c) => c is '.' or '!' or '?' or '…' or ':' or ';';

    /// <summary>Cuántas letras tiene: un carácter de japonés o chino vale por tres (dice tanto como una palabra corta).</summary>
    static int Letters(string text, int from, int to)
    {
        var n = 0;
        for (var i = from; i < to; i++)
            if (char.IsLetterOrDigit(text[i])) n += text[i] >= '　' ? 3 : 1;
        return n;
    }
}

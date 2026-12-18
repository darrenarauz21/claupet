using System.Text;

namespace Claupet;

/// <summary>
/// Un valor de un JSON que todavía está llegando: lo que ya se puede leer, y si ya terminó de llegar (Complete). Un texto
/// a medias trae lo que llegó hasta ahí, ya sin escapes; un número a medias no se da por completo (le pueden faltar cifras).
/// </summary>
abstract record PartialValue(bool Complete);

sealed record PartialObject(IReadOnlyList<KeyValuePair<string, PartialValue>> Members, bool Complete) : PartialValue(Complete)
{
    /// <summary>El valor de esa clave (la primera vez que aparece), o null si todavía no llegó.</summary>
    public PartialValue? this[string key] => Members.FirstOrDefault(m => m.Key == key).Value;
}

sealed record PartialArray(IReadOnlyList<PartialValue> Items, bool Complete) : PartialValue(Complete);

sealed record PartialString(string Value, bool Complete) : PartialValue(Complete);

/// <summary>Un número, true, false o null, tal como está escrito.</summary>
sealed record PartialScalar(string Raw, bool Complete) : PartialValue(Complete);

/// <summary>
/// Lee un JSON cortado en cualquier punto (la entrada de una herramienta mientras el modelo la escribe, input_json_delta):
/// devuelve lo que ya se puede leer. Una clave sin su valor no aparece; un escape a medias (una barra sola, un \u sin sus
/// cuatro cifras, la primera mitad de un par sustituto) se calla hasta que llega entero, así un texto nunca trae una letra
/// que después cambia. Lo que no es JSON corta la lectura ahí. Sin dependencias: se prueba con textos.
/// </summary>
static class PartialJson
{
    /// <summary>El valor que ya se puede leer; null si todavía no llegó nada que leer.</summary>
    public static PartialValue? Parse(string text)
    {
        var reader = new Reader(text);
        reader.SkipSpace();
        return reader.Value();
    }

    sealed class Reader(string text)
    {
        int _at;

        bool End => _at >= text.Length;

        public void SkipSpace()
        {
            while (!End && text[_at] is ' ' or '\t' or '\n' or '\r') _at++;
        }

        /// <summary>Un valor desde aquí; null si no llegó (o no se entiende).</summary>
        public PartialValue? Value()
        {
            if (End) return null;
            return text[_at] switch
            {
                '{' => Object(),
                '[' => Array(),
                '"' => String(),
                _ => Scalar(),
            };
        }

        PartialObject Object()
        {
            _at++; // {
            var members = new List<KeyValuePair<string, PartialValue>>();
            while (true)
            {
                SkipSpace();
                if (End) return new PartialObject(members, false);
                if (text[_at] == '}')
                {
                    _at++;
                    return new PartialObject(members, true);
                }
                if (text[_at] == ',')
                {
                    _at++;
                    continue;
                }
                if (text[_at] != '"') return new PartialObject(members, false); // no es JSON: hasta aquí
                var key = String();
                if (!key.Complete) return new PartialObject(members, false);
                SkipSpace();
                if (End || text[_at] != ':') return new PartialObject(members, false);
                _at++;
                SkipSpace();
                if (Value() is not { } value) return new PartialObject(members, false);
                members.Add(new(key.Value, value));
                if (!value.Complete) return new PartialObject(members, false);
            }
        }

        PartialArray Array()
        {
            _at++; // [
            var items = new List<PartialValue>();
            while (true)
            {
                SkipSpace();
                if (End) return new PartialArray(items, false);
                if (text[_at] == ']')
                {
                    _at++;
                    return new PartialArray(items, true);
                }
                if (text[_at] == ',')
                {
                    _at++;
                    continue;
                }
                if (Value() is not { } value) return new PartialArray(items, false);
                items.Add(value);
                if (!value.Complete) return new PartialArray(items, false);
            }
        }

        PartialString String()
        {
            _at++; // "
            var value = new StringBuilder();
            while (!End)
            {
                var c = text[_at];
                if (c == '"')
                {
                    _at++;
                    return new PartialString(value.ToString(), true);
                }
                if (c != '\\')
                {
                    // La primera mitad de un emoji sin la segunda (si llegó así, sin escape): espera a la otra.
                    if (char.IsHighSurrogate(c) && _at + 1 >= text.Length) break;
                    value.Append(c);
                    _at++;
                    continue;
                }
                if (_at + 1 >= text.Length) break; // la barra sola: el escape todavía no llegó
                var e = text[_at + 1];
                if (e == 'u')
                {
                    if (Hex(_at + 2) is not { } code) break; // las cuatro cifras todavía no llegan
                    if (char.IsHighSurrogate(code))
                    {
                        // Un par sustituto (un emoji, por ejemplo): las dos mitades juntas, o ninguna.
                        if (_at + 12 > text.Length)
                        {
                            // Si lo que sigue ya no puede ser la otra mitad, va el reemplazo y se sigue.
                            if (!CouldBeLow(_at + 6)) { value.Append('�'); _at += 6; continue; }
                            break;
                        }
                        if (text[_at + 6] == '\\' && text[_at + 7] == 'u' && Hex(_at + 8) is { } low && char.IsLowSurrogate(low))
                        {
                            value.Append(code).Append(low);
                            _at += 12;
                            continue;
                        }
                        value.Append('�');
                        _at += 6;
                        continue;
                    }
                    value.Append(char.IsLowSurrogate(code) ? '�' : code);
                    _at += 6;
                    continue;
                }
                value.Append(e switch
                {
                    'n' => '\n',
                    't' => '\t',
                    'r' => '\r',
                    'b' => '\b',
                    'f' => '\f',
                    _ => e, // \" \\ \/ (y cualquier otro, tal cual)
                });
                _at += 2;
            }
            _at = text.Length;
            return new PartialString(value.ToString(), false);
        }

        /// <summary>Cuatro cifras hexadecimales desde ahí; null si todavía no llegaron enteras (o no lo son).</summary>
        char? Hex(int from)
        {
            if (from + 4 > text.Length) return null;
            var code = 0;
            for (var i = from; i < from + 4; i++)
            {
                var d = text[i] switch
                {
                    >= '0' and <= '9' => text[i] - '0',
                    >= 'a' and <= 'f' => text[i] - 'a' + 10,
                    >= 'A' and <= 'F' => text[i] - 'A' + 10,
                    _ => -1,
                };
                if (d < 0) return null;
                code = code * 16 + d;
            }
            return (char)code;
        }

        /// <summary>Si lo que llegó desde ahí todavía puede ser el comienzo de «\uDC00»…«\uDFFF».</summary>
        bool CouldBeLow(int from)
        {
            const string shape = "\\uD";
            for (var i = 0; i < 3 && from + i < text.Length; i++)
                if (char.ToUpperInvariant(text[from + i]) != char.ToUpperInvariant(shape[i])) return false;
            if (from + 3 < text.Length && "CDEFcdef".IndexOf(text[from + 3]) < 0) return false;
            return true;
        }

        PartialScalar? Scalar()
        {
            var start = _at;
            while (!End && text[_at] is not (',' or '}' or ']' or ' ' or '\t' or '\n' or '\r')) _at++;
            var raw = text[start.._at];
            if (raw.Length == 0) return null;
            // Al final del texto no se sabe si terminó (un número puede seguir; «tr» todavía no es true).
            var closed = !End;
            if (raw is "true" or "false" or "null") return new PartialScalar(raw, closed);
            if (raw[0] is '-' or (>= '0' and <= '9')) return new PartialScalar(raw, closed);
            return null;
        }
    }
}

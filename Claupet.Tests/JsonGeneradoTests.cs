using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Claupet.Tests;

/// <summary>
/// El JSON generado al compilar (IndentedJson y CompactJson) escribe y lee los mismos archivos que antes, con reflexión:
/// cada tipo se llena entero, así una propiedad nueva queda cubierta sin tocar esta prueba.
/// </summary>
public sealed class JsonGeneradoTests
{
    static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    [Fact]
    public void LosArchivosConSangriaQuedanIguales()
    {
        Same(IndentedJson.Default.AppSettings, Indented);
        Same(IndentedJson.Default.DictionaryStringDayRecord, Indented);
        Same(IndentedJson.Default.InstallRecord, Indented);
        Same(IndentedJson.Default.TrustData, Indented);
    }

    [Fact]
    public void LosArchivosSinSangriaQuedanIguales()
    {
        Same(CompactJson.Default.DictionaryStringString, JsonSerializerOptions.Default);
        Same(CompactJson.Default.UsageCache, JsonSerializerOptions.Default);
        Same(CompactJson.Default.UsageGateEntries, JsonSerializerOptions.Default);
        Same(CompactJson.Default.ConsoleText, JsonSerializerOptions.Default);
        Same(CompactJson.Default.TerminalProjects, JsonSerializerOptions.Default);
        Same(CompactJson.Default.TerminalRecents, JsonSerializerOptions.Default);
        Same(CompactJson.Default.TerminalOpenTabs, JsonSerializerOptions.Default);
    }

    static void Same<T>(JsonTypeInfo<T> generated, JsonSerializerOptions reflection)
    {
        var full = (T)Fill(typeof(T))!;
        var expected = JsonSerializer.Serialize(full, reflection);
        Assert.Equal(expected, JsonSerializer.Serialize(full, generated));
        Assert.Equal(expected, JsonSerializer.Serialize(JsonSerializer.Deserialize(expected, generated), reflection));
        // Un archivo de una versión anterior no trae todo: lo que falta queda con su valor de siempre.
        Assert.Equal(JsonSerializer.Serialize(JsonSerializer.Deserialize<T>("{}", reflection), reflection),
            JsonSerializer.Serialize(JsonSerializer.Deserialize("{}", generated), reflection));
    }

    /// <summary>Un valor con todo puesto, distinto del que trae por defecto.</summary>
    static object? Fill(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(string)) return "ñandú <a> \"b\"";
        if (type == typeof(bool)) return true;
        if (type == typeof(DateTimeOffset)) return new DateTimeOffset(2026, 12, 8, 13, 17, 32, 125, TimeSpan.FromHours(-5));
        if (type == typeof(DateTime)) return new DateTime(2026, 12, 8, 18, 17, 32, 125, DateTimeKind.Utc);
        if (type == typeof(DateOnly)) return new DateOnly(2026, 12, 8);
        if (type.IsEnum) return Enum.GetValues(type).Cast<object>().Last();
        if (type.IsPrimitive) return Convert.ChangeType(7, type, System.Globalization.CultureInfo.InvariantCulture);
        if (type.IsArray)
        {
            var array = Array.CreateInstance(type.GetElementType()!, 1);
            array.SetValue(Fill(type.GetElementType()!), 0);
            return array;
        }
        if (typeof(IDictionary).IsAssignableFrom(type))
        {
            var map = (IDictionary)Activator.CreateInstance(type)!;
            map.Add(Fill(type.GetGenericArguments()[0])!, Fill(type.GetGenericArguments()[1]));
            return map;
        }
        if (typeof(IList).IsAssignableFrom(type))
        {
            var list = (IList)Activator.CreateInstance(type)!;
            list.Add(Fill(type.GetGenericArguments()[0]));
            return list;
        }
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(HashSet<>))
        {
            var set = Activator.CreateInstance(type)!;
            type.GetMethod(nameof(HashSet<int>.Add))!.Invoke(set, [Fill(type.GetGenericArguments()[0])]);
            return set;
        }
        var constructor = type.GetConstructors().OrderBy(c => c.GetParameters().Length).Last();
        var value = constructor.Invoke(constructor.GetParameters().Select(p => Fill(p.ParameterType)).ToArray());
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            if (property.SetMethod is { IsPublic: true } && property.GetIndexParameters().Length == 0)
                property.SetValue(value, property.PropertyType == typeof(bool) ? !(bool)property.GetValue(value)! : Fill(property.PropertyType));
        return value;
    }
}

using System.Text.Json.Serialization;

namespace Claupet;

/// <summary>
/// El JSON que se lee al abrir la bandeja y la Console, generado al compilar: sin reflexión, arranca más rápido. Cada
/// contexto lleva las mismas opciones que usaban esas llamadas, así los archivos en disco quedan iguales. Este, con
/// sangría (WriteIndented): settings.json, history.json y lo de las extensiones.
/// </summary>
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(Dictionary<string, DayRecord>))]
[JsonSerializable(typeof(InstallRecord))]
[JsonSerializable(typeof(TrustStore.Data), TypeInfoPropertyName = "TrustData")]
sealed partial class IndentedJson : JsonSerializerContext;

/// <summary>
/// Como IndentedJson, con las opciones de siempre (sin sangría): el idioma, la caché del consumo, uso.json y los
/// archivos de la Console.
/// </summary>
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(UsageLedger.Stored), TypeInfoPropertyName = "UsageCache")]
[JsonSerializable(typeof(Dictionary<string, UsageGate.Entry>), TypeInfoPropertyName = "UsageGateEntries")]
[JsonSerializable(typeof(ConsoleText))]
[JsonSerializable(typeof(TerminalProjects))]
[JsonSerializable(typeof(TerminalRecents))]
[JsonSerializable(typeof(TerminalPane.OpenTabs), TypeInfoPropertyName = "TerminalOpenTabs")]
sealed partial class CompactJson : JsonSerializerContext;

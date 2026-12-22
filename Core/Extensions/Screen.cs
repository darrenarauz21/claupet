using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Claupet;

/// <summary>
/// La pantalla propia de una extensión («screen» del manifiesto): una página del paquete, entera en un solo HTML, que se
/// abre dentro de Claupet Console. Icon: los trazos de un ícono de 24×24 (los datos de un path de SVG); Color e IconColor:
/// los de su teja, en #RRGGBB.
/// </summary>
sealed record ScreenSpec(string Page, string? Icon, string? Color, string? IconColor)
{
    /// <summary>Lo más que pesa la página.</summary>
    public const int MaxPage = 4 << 20;

    static readonly Regex PathData = new(@"^[MmLlHhVvCcSsQqTtAaZz0-9 ,.+-]{1,4000}$", RegexOptions.CultureInvariant);
    static readonly Regex Hex = new("^#[0-9a-fA-F]{6}$", RegexOptions.CultureInvariant);

    public static bool ValidIcon(string text) => PathData.IsMatch(text);
    public static bool ValidColor(string text) => Hex.IsMatch(text);
}

/// <summary>Una extensión encendida con pantalla, como se la dice la bandeja a la Console. Page: la ruta del archivo en el equipo.</summary>
sealed record ExtensionScreen(string Id, string Name, string Version, string Page, string? Icon = null, string? Color = null, string? IconColor = null);

/// <summary>
/// Lo que va y viene entre la página de una extensión y la extensión: la página llama a claupet.call(método, params), la
/// Console lo manda por la tubería y la bandeja se lo pide a la extensión con «screen/request».
/// </summary>
static class ExtensionScreens
{
    public const string Method = "screen/request";

    /// <summary>Lo que se espera a la extensión; con «wait», lo que se espera a la persona (elegir un archivo).</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(30), PersonPatience = TimeSpan.FromMinutes(10);

    /// <summary>Las encendidas que traen pantalla, por nombre.</summary>
    public static IReadOnlyList<ExtensionScreen> Of(ExtensionManager manager) =>
        [.. manager.Skills.Where(e => e.Manifest.Screen is not null).Select(e => new ExtensionScreen(e.Id, e.Manifest.Name.Text, e.Manifest.Version.ToString(),
            e.FileOf(e.Manifest.Screen!.Page), e.Manifest.Screen.Icon, e.Manifest.Screen.Color, e.Manifest.Screen.IconColor)).OrderBy(s => s.Name, StringComparer.CurrentCulture)];

    /// <summary>
    /// Atiende lo que pidió la página (request: id, method, params y wait) y devuelve lo que se le manda: {t: "reply", id} con
    /// «result» o «error». Con «down», la extensión no está o no contestó.
    /// </summary>
    public static async Task<string> AnswerAsync(ExtensionManager manager, string id, string request, CancellationToken cancel = default)
    {
        JsonObject reply = new() { ["t"] = "reply" };
        try
        {
            using var doc = JsonDocument.Parse(request);
            var root = doc.RootElement;
            reply["id"] = Json.Str(root, "id");
            if (manager.Find(id) is not { Manifest.Screen: not null } ext) throw new ExtensionUnavailableException(L.T("La extensión ya no está instalada."));
            var parameters = root.TryGetProperty("params", out var p) && p.ValueKind == JsonValueKind.Object ? JsonNode.Parse(p.GetRawText()) : new JsonObject();
            var waits = root.TryGetProperty("wait", out var w) && w.ValueKind == JsonValueKind.True;
            var result = await manager.CallAsync(ext.Id, Method,
                new JsonObject { ["method"] = Json.Str(root, "method") ?? "", ["params"] = parameters, ["language"] = L.Language },
                cancel, timeout: waits ? PersonPatience : Patience);
            reply["result"] = result.ValueKind == JsonValueKind.Undefined ? null : JsonNode.Parse(result.GetRawText());
        }
        catch (ExtensionUnavailableException ex)
        {
            reply["error"] = ex.Message;
            reply["down"] = true;
        }
        catch (JsonRpcException ex)
        {
            reply["error"] = ex.Message;
            if (ex.Code is JsonRpcException.ConnectionClosed or JsonRpcException.Timeout) reply["down"] = true;
        }
        catch (JsonException ex) { reply["error"] = ex.Message; }
        return reply.ToJsonString();
    }

    static readonly Regex Head = new(@"<head(\s[^>]*)?>", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>
    /// La página con lo que Claupet le pone al principio: los colores y la letra del tema (variables --claupet-…), el idioma
    /// y claupet.call. Avisa sola que está lista.
    /// </summary>
    public static string Page(string html, string language, bool dark, IReadOnlyDictionary<string, string> theme)
    {
        var variables = string.Concat(theme.Select(v => $"--claupet-{v.Key}:{v.Value};"));
        var start = $"<style>:root{{color-scheme:{(dark ? "dark" : "light")};{variables}}}</style><script>"
            + Bridge.Replace("__LANGUAGE__", JsonSerializer.Serialize(language), StringComparison.Ordinal)
                .Replace("__DARK__", dark ? "true" : "false", StringComparison.Ordinal) + "</script>";
        return Head.Match(html) is { Success: true } head ? html.Insert(head.Index + head.Length, start)
            : "<!doctype html><html><head><meta charset=\"utf-8\">" + start + "</head>" + html + "</html>";
    }

    const string Bridge = """
        (function(){
          var waiting={},count=0,mine=Math.random().toString(36).slice(2)+'-';
          function web(){return window.chrome&&chrome.webview}
          window.claupet={language:__LANGUAGE__,dark:__DARK__,call:function(method,params,options){
            return new Promise(function(ok,fail){
              var id=mine+(++count);waiting[id]=[ok,fail];
              web().postMessage({t:'call',id:id,method:method,params:params||{},wait:!!(options&&options.wait)});
            });
          }};
          if(!web())return;
          web().addEventListener('message',function(e){
            var m=typeof e.data==='string'?JSON.parse(e.data):e.data,w=m&&m.t==='reply'&&waiting[m.id];
            if(!w)return;
            delete waiting[m.id];
            if(m.error!==undefined)w[1](new Error(m.error));else w[0](m.result);
          });
          addEventListener('DOMContentLoaded',function(){web().postMessage({t:'ready'})});
        })();
        """;
}

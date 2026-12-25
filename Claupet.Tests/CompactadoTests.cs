using System.Text.Json;

namespace Claupet.Tests;

/// <summary>
/// El compactado se ve igual con cualquier agente: un paso que gira mientras el agente resume la conversación y que al
/// terminar dice de cuánto a cuánto bajó el contexto. Antes la barra seguía en 97 % sin ningún aviso mientras tanto.
/// </summary>
public sealed class CompactadoTests
{
    static AgentTranscript Claude()
    {
        var t = new AgentTranscript();
        t.Apply("""{"type":"system","subtype":"init","cwd":"C:\\proyecto","session_id":"s-1","model":"claude-opus-5-5","permissionMode":"default"}""");
        t.Ask("sigue");
        t.Apply("""{"type":"assistant","message":{"id":"m1","model":"claude-opus-5-5","usage":{"input_tokens":10,"cache_read_input_tokens":967566},"content":[{"type":"text","text":"Voy."}]}}""");
        t.Apply("""{"type":"result","subtype":"success","is_error":false,"duration_ms":10,"num_turns":1,"total_cost_usd":0.01,"modelUsage":{"claude-opus-5-5":{"contextWindow":1000000},"claude-haiku-5-5":{"contextWindow":200000}}}""");
        return t;
    }

    static AgentBlock Compact(AgentTranscript t) => Assert.Single(t.Blocks, b => b.Tool == AgentTranscript.CompactTool);

    [Fact]
    public void ClaudeCodeCompactaYSeVeElPasoConLosTokens()
    {
        var t = Claude();
        Assert.Equal(97, Math.Round(t.ContextPercent!.Value));
        t.Ask("te pedí la ruta");
        t.Apply("""{"type":"system","subtype":"status","status":"compacting","session_id":"s-1"}""");
        t.Apply("""{"type":"system","subtype":"status","status":"compacting","session_id":"s-1"}"""); // lo repite cada 30 s
        var step = Compact(t);
        Assert.True(t.Compacting);
        Assert.Equal(StepState.Running, step.State);
        Assert.Equal(L.T("compactando la conversación"), AgentSteps.Verb(step));

        t.Apply("""{"type":"system","subtype":"compact_boundary","session_id":"s-1","compact_metadata":{"trigger":"auto","pre_tokens":978809,"post_tokens":27003,"duration_ms":90599}}""");
        t.Apply("""{"type":"system","subtype":"status","status":null,"compact_result":"success","session_id":"s-1"}""");
        Assert.False(t.Compacting);
        Assert.Equal(StepState.Done, step.State);
        Assert.Equal(L.T("{0:N0} → {1:N0} tokens", 978809L, 27003L), step.Text);
        Assert.Equal(L.T("compactó la conversación"), AgentSteps.Verb(step));
        Assert.Equal(27003, t.ContextUsed); // la barra baja enseguida, sin esperar la próxima respuesta
    }

    [Fact]
    public void SiFallaElCompactadoQuedaConSuError()
    {
        var t = Claude();
        t.Apply("""{"type":"system","subtype":"status","status":"compacting"}""");
        t.Apply("""{"type":"system","subtype":"status","status":null,"compact_result":"failed","compact_error":"aborted"}""");
        var step = Compact(t);
        Assert.Equal(StepState.Failed, step.State);
        Assert.Equal("aborted", step.Output);
        Assert.False(t.Compacting);
    }

    [Fact]
    public void ElContextoEsElDelModeloQueResponde()
    {
        var t = Claude();
        Assert.Equal(1000000, t.ContextWindow);
        // Pasa a un modelo de 200 k: el porcentaje es el de ese modelo, no el del más grande que se usó.
        t.Apply("""{"type":"assistant","message":{"id":"m2","model":"claude-haiku-5-5","usage":{"input_tokens":150000},"content":[{"type":"text","text":"Hola."}]}}""");
        t.Apply("""{"type":"result","subtype":"success","is_error":false,"duration_ms":10,"num_turns":1,"total_cost_usd":0.01,"modelUsage":{"claude-opus-5-5":{"contextWindow":1000000},"claude-haiku-5-5":{"contextWindow":200000}}}""");
        Assert.Equal(200000, t.ContextWindow);
        Assert.Equal(75, Math.Round(t.ContextPercent!.Value));
    }

    [Fact]
    public void EnClaudeCodeUnaCaidaSinAvisoNoEsUnCompactado()
    {
        var t = Claude();
        t.Apply("""{"type":"assistant","message":{"id":"m3","model":"claude-opus-5-5","usage":{"input_tokens":5000},"content":[{"type":"text","text":"Nuevo."}]}}""");
        Assert.DoesNotContain(t.Blocks, b => b.Tool == AgentTranscript.CompactTool);
        Assert.Equal(5000, t.ContextUsed);
    }

    static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public void CodexCompactaConSuItem()
    {
        var t = new AgentTranscript();
        var changed = new List<AgentBlock>();
        t.CodexNotification("thread/tokenUsage/updated", Json("""{"tokenUsage":{"total":{"totalTokens":250000},"last":{"totalTokens":250000},"modelContextWindow":272000}}"""), changed);
        t.CodexNotification("item/started", Json("""{"item":{"type":"contextCompaction","id":"c-1"}}"""), changed);
        Assert.True(t.Compacting);
        t.CodexNotification("item/completed", Json("""{"item":{"type":"contextCompaction","id":"c-1"}}"""), changed);
        // El aviso viejo que manda también no suma otro paso.
        t.CodexNotification("thread/compacted", Json("""{"threadId":"t-1","turnId":"u-1"}"""), changed);
        var step = Compact(t);
        Assert.Equal(StepState.Done, step.State);
        // Codex no dice cuánto quedó: lo dice el próximo uso.
        t.CodexNotification("thread/tokenUsage/updated", Json("""{"tokenUsage":{"total":{"totalTokens":270000},"last":{"totalTokens":20000},"modelContextWindow":272000}}"""), changed);
        Assert.Equal(L.T("{0:N0} → {1:N0} tokens", 250000L, 20000L), step.Text);
        Assert.Equal(20000, t.ContextUsed);
    }

    [Fact]
    public void UnAgenteQueNoAvisaCompactaCuandoElContextoCaeDeGolpe()
    {
        var t = new AgentTranscript();
        var changed = new List<AgentBlock>();
        t.AcpUpdate(Json("""{"sessionUpdate":"usage_update","used":900000,"size":1000000}"""), changed);
        t.AcpUpdate(Json("""{"sessionUpdate":"usage_update","used":905000,"size":1000000}"""), changed);
        Assert.DoesNotContain(t.Blocks, b => b.Tool == AgentTranscript.CompactTool);
        t.AcpUpdate(Json("""{"sessionUpdate":"usage_update","used":40000,"size":1000000}"""), changed);
        var step = Compact(t);
        Assert.Equal(StepState.Done, step.State);
        Assert.Equal(L.T("{0:N0} → {1:N0} tokens", 905000L, 40000L), step.Text);
        // Con poco contexto usado, una caída no es un compactado.
        t.AcpUpdate(Json("""{"sessionUpdate":"usage_update","used":10000,"size":1000000}"""), changed);
        Assert.Single(t.Blocks, b => b.Tool == AgentTranscript.CompactTool);
    }
}

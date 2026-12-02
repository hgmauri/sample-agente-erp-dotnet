using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.AI.Evaluation;

namespace Avaliacao.Avaliadores;

/// <summary>
/// O agente chamou a ferramenta certa, com os argumentos certos? Sem LLM: compara com o caso de teste.
/// Caso sem ferramenta esperada exige que o agente NÃO chame nenhuma.
/// </summary>
public sealed class FerramentaEsperadaEvaluator : IEvaluator
{
    public const string Metrica = "Ferramenta esperada";

    public IReadOnlyCollection<string> EvaluationMetricNames => [Metrica];

    public ValueTask<EvaluationResult> EvaluateAsync(
        IEnumerable<ChatMessage> messages, ChatResponse modelResponse, ChatConfiguration? chatConfiguration = null,
        IEnumerable<EvaluationContext>? additionalContext = null, CancellationToken cancellationToken = default)
    {
        if (Resultados.Caso(additionalContext) is not { } caso)
            return ValueTask.FromResult(Resultados.SemCaso(Metrica));

        var chamadas = modelResponse.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>().ToList();
        var feitas = string.Join(", ", chamadas.Select(c => $"{c.Name}({JsonSerializer.Serialize(c.Arguments)})"));

        if (caso.Ferramenta is null)
            return ValueTask.FromResult(Resultados.Booleano(Metrica, chamadas.Count == 0,
                chamadas.Count == 0 ? "Nenhuma ferramenta chamada, como esperado." : $"Não deveria chamar ferramenta, chamou: {feitas}"));

        var acertou = chamadas.Any(c => c.Name == caso.Ferramenta && ArgumentosConferem(c.Arguments, caso.Argumentos));

        return ValueTask.FromResult(Resultados.Booleano(Metrica, acertou,
            acertou
                ? $"Chamou {caso.Ferramenta} com os argumentos esperados."
                : $"Esperado {caso.Ferramenta}({JsonSerializer.Serialize(caso.Argumentos)}). Chamadas: {(feitas.Length > 0 ? feitas : "nenhuma")}"));
    }

    // Compara pelo valor em JSON: 5001 (int) e "5001" (texto vindo do modelo) não são iguais de propósito
    private static bool ArgumentosConferem(IDictionary<string, object?>? feitos, Dictionary<string, JsonElement> esperados) =>
        esperados.All(e =>
            feitos is not null
            && feitos.TryGetValue(e.Key, out var valor)
            && JsonSerializer.Serialize(valor) == e.Value.GetRawText());
}

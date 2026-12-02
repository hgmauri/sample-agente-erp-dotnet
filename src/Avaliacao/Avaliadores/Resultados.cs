using Microsoft.Extensions.AI;
using Microsoft.Extensions.AI.Evaluation;

namespace Avaliacao.Avaliadores;

internal static class Resultados
{
    public static EvaluationResult Booleano(string metrica, bool passou, string motivo)
    {
        var resultado = new BooleanMetric(metrica, passou, motivo)
        {
            Interpretation = new EvaluationMetricInterpretation(
                passou ? EvaluationRating.Good : EvaluationRating.Unacceptable,
                failed: !passou,
                reason: motivo),
        };
        return new EvaluationResult(resultado);
    }

    public static EvaluationResult SemCaso(string metrica)
    {
        var resultado = new BooleanMetric(metrica);
        resultado.AddDiagnostics(EvaluationDiagnostic.Error($"{nameof(CasoDeTesteContext)} não informado."));
        return new EvaluationResult(resultado);
    }

    public static CasoDeTeste? Caso(IEnumerable<EvaluationContext>? contexto) =>
        contexto?.OfType<CasoDeTesteContext>().FirstOrDefault()?.Caso;

    /// <summary>Texto final do agente: a última mensagem do assistente, sem chamadas de ferramenta.</summary>
    public static string TextoFinal(ChatResponse resposta) =>
        resposta.Messages.LastOrDefault(m => m.Role == ChatRole.Assistant && !string.IsNullOrWhiteSpace(m.Text))?.Text ?? "";

    /// <summary>Tudo que as ferramentas devolveram nesta resposta.</summary>
    public static string ResultadosDasFerramentas(ChatResponse resposta) =>
        string.Join("\n", resposta.Messages
            .SelectMany(m => m.Contents)
            .OfType<FunctionResultContent>()
            .Select(r => r.Result?.ToString()));
}

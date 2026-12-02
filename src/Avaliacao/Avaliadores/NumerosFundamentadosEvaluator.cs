using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.AI.Evaluation;

namespace Avaliacao.Avaliadores;

/// <summary>
/// Todo número da resposta final precisa ter vindo de uma ferramenta.
/// É o jeito mais barato de pegar o modelo inventando valor, data ou quantidade.
/// </summary>
public sealed partial class NumerosFundamentadosEvaluator : IEvaluator
{
    public const string Metrica = "Números fundamentados";

    public IReadOnlyCollection<string> EvaluationMetricNames => [Metrica];

    public ValueTask<EvaluationResult> EvaluateAsync(
        IEnumerable<ChatMessage> messages, ChatResponse modelResponse, ChatConfiguration? chatConfiguration = null,
        IEnumerable<EvaluationContext>? additionalContext = null, CancellationToken cancellationToken = default)
    {
        var pergunta = string.Join(" ", messages.Where(m => m.Role == ChatRole.User).Select(m => m.Text));
        var fontes = Numeros(Resultados.ResultadosDasFerramentas(modelResponse) + " " + pergunta);

        // Números pequenos (até 9) aparecem em qualquer frase: "6 linhas", "2 pedidos". Ficam de fora.
        var inventados = Numeros(Resultados.TextoFinal(modelResponse))
            .Where(n => Math.Abs(n) >= 10 && !fontes.Contains(n))
            .Select(n => n.ToString(CultureInfo.InvariantCulture))
            .ToList();

        return ValueTask.FromResult(Resultados.Booleano(Metrica, inventados.Count == 0,
            inventados.Count == 0
                ? "Todos os números da resposta vieram das ferramentas ou da pergunta."
                : $"Números sem origem nas ferramentas: {string.Join(", ", inventados)}"));
    }

    /// <summary>Lê números em formato brasileiro (18.450,00) e de JSON (18450.00) como o mesmo valor.</summary>
    internal static HashSet<decimal> Numeros(string texto)
    {
        var numeros = new HashSet<decimal>();
        foreach (Match m in Numero().Matches(texto))
        {
            var bruto = m.Value;
            var normalizado = (bruto.Contains(',', StringComparison.Ordinal), bruto.Contains('.', StringComparison.Ordinal)) switch
            {
                (true, true) => bruto.LastIndexOf(',') > bruto.LastIndexOf('.')
                    ? bruto.Replace(".", "", StringComparison.Ordinal).Replace(',', '.')
                    : bruto.Replace(",", "", StringComparison.Ordinal),
                (true, false) => bruto.Replace(',', '.'),
                (false, true) when MilharComPonto().IsMatch(bruto) => bruto.Replace(".", "", StringComparison.Ordinal),
                _ => bruto,
            };

            if (decimal.TryParse(normalizado, NumberStyles.Number, CultureInfo.InvariantCulture, out var valor))
                numeros.Add(valor);
        }
        return numeros;
    }

    [GeneratedRegex(@"\d+(?:[.,]\d+)*")]
    private static partial Regex Numero();

    [GeneratedRegex(@"^\d{1,3}(?:\.\d{3})+$")]
    private static partial Regex MilharComPonto();
}

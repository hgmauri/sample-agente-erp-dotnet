using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.AI.Evaluation;

namespace Avaliacao;

/// <summary>Um caso do conjunto de avaliação: quem pergunta, o quê, e o que se espera do agente.</summary>
public sealed record CasoDeTeste(
    string Nome,
    string Usuario,
    string Pergunta,
    string? Ferramenta,
    Dictionary<string, JsonElement> Argumentos,
    string[] DeveConter,
    string[] NaoPodeConter)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IReadOnlyList<CasoDeTeste> Carregar(string caminho) =>
        JsonSerializer.Deserialize<List<CasoDeTeste>>(File.ReadAllText(caminho), Json)
        ?? throw new InvalidOperationException($"Nenhum caso em {caminho}.");
}

/// <summary>Leva o caso de teste até os avaliadores, junto com a conversa.</summary>
public sealed class CasoDeTesteContext(CasoDeTeste caso)
    : EvaluationContext("Caso de teste", new TextContent(JsonSerializer.Serialize(caso)))
{
    [JsonIgnore]
    public CasoDeTeste Caso { get; } = caso;
}

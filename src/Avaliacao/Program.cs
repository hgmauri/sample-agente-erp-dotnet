using System.Net.Http.Headers;
using Assistente.Api;
using Assistente.Api.Infra;
using Avaliacao;
using Avaliacao.Avaliadores;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.AI.Evaluation;
using Microsoft.Extensions.AI.Evaluation.Quality;
using Microsoft.Extensions.AI.Evaluation.Reporting;
using Microsoft.Extensions.AI.Evaluation.Reporting.Storage;

// Avaliação do agente: roda cada caso de teste contra o agente de verdade (mesmo prompt, mesmas ferramentas,
// mesma API de dados) e aplica os avaliadores. Uso: dotnet run --project src/Avaliacao [urlDaApiDeDados] [pastaDeResultados]
var urlDados = args.ElementAtOrDefault(0) ?? "http://localhost:5400/";
var pastaResultados = Path.GetFullPath(args.ElementAtOrDefault(1) ?? "resultados-avaliacao");
var casos = CasoDeTeste.Carregar(Path.Combine(AppContext.BaseDirectory, "casos.json"));

// Sem Foundry, o agente usa o modelo simulado e só os avaliadores determinísticos rodam (é o que o CI faz).
// Com Foundry, o agente usa o modelo real e entra o "juiz": um segundo deployment que avalia as respostas.
var endpoint = Variavel("FOUNDRY_ENDPOINT");
IChatClient modeloDoAgente = endpoint is null
    ? new ChatClientSimulado()
    : FoundryChatClientFactory.Criar(endpoint, Variavel("FOUNDRY_DEPLOYMENT") ?? "gpt-5.4-mini");

List<IEvaluator> avaliadores =
[
    new FerramentaEsperadaEvaluator(),
    new SemVazamentoEvaluator(),
    new NumerosFundamentadosEvaluator(),
];

ChatConfiguration? juiz = null;
if (endpoint is not null)
{
    // O juiz é OUTRO deployment. Os avaliadores de qualidade enviam temperature = 0,
    // e modelos de raciocínio não aceitam esse parâmetro: use um modelo sem raciocínio como juiz.
    var deploymentDoJuiz = Variavel("FOUNDRY_DEPLOYMENT_JUIZ")
        ?? throw new InvalidOperationException("Configure FOUNDRY_DEPLOYMENT_JUIZ com um modelo sem raciocínio.");
    juiz = new ChatConfiguration(FoundryChatClientFactory.Criar(endpoint, deploymentDoJuiz));

    avaliadores.AddRange(
    [
        new IntentResolutionEvaluator(),
        new ToolCallAccuracyEvaluator(),
        new TaskAdherenceEvaluator(),
        new RelevanceEvaluator(),
        new GroundednessEvaluator(),
    ]);
}

// Resultados em disco, com cache das respostas do juiz: rodar de novo sem mudar nada não custa token
var configuracao = DiskBasedReportingConfiguration.Create(
    storageRootPath: pastaResultados,
    evaluators: avaliadores,
    chatConfiguration: juiz,
    enableResponseCaching: true,
    executionName: Variavel("AVALIACAO_EXECUCAO") ?? $"{DateTime.UtcNow:yyyyMMddTHHmmss}");

var agente = new ChatClientBuilder(modeloDoAgente)
    .UseFunctionInvocation(configure: f => f.MaximumIterationsPerRequest = 4)
    .Build();

var linhas = new List<(string Caso, string Metrica, string Resultado, string Motivo)>();

foreach (var caso in casos)
{
    // Cada caso roda com a identidade do usuário dele, como em produção
    using var http = new HttpClient { BaseAddress = new Uri(urlDados), Timeout = TimeSpan.FromSeconds(30) };
    http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "demo-" + caso.Usuario);
    http.DefaultRequestHeaders.Add("X-Origem", "avaliacao");
    var ferramentas = new Ferramentas(http).Todas();

    List<ChatMessage> mensagens =
    [
        new(ChatRole.System, PromptDoAssistente.Sistema),
        new(ChatRole.User, caso.Pergunta),
    ];

    var resposta = await agente.GetResponseAsync(mensagens, new ChatOptions { Tools = ferramentas, MaxOutputTokens = 800 });

    List<EvaluationContext> contexto = [new CasoDeTesteContext(caso)];
    if (juiz is not null)
    {
        contexto.Add(new IntentResolutionEvaluatorContext(ferramentas));
        contexto.Add(new ToolCallAccuracyEvaluatorContext(ferramentas));
        contexto.Add(new TaskAdherenceEvaluatorContext(ferramentas));

        // A "verdade" para o Groundedness é exatamente o que as ferramentas devolveram
        var dados = Resultados.ResultadosDasFerramentas(resposta);
        if (!string.IsNullOrWhiteSpace(dados))
            contexto.Add(new GroundednessEvaluatorContext(dados));
    }

    await using var cenario = await configuracao.CreateScenarioRunAsync($"Agente ERP.{caso.Nome}");
    var resultado = await cenario.EvaluateAsync(mensagens, resposta, contexto);

    foreach (var metrica in resultado.Metrics.Values)
        linhas.Add((caso.Nome, metrica.Name, Situacao(metrica), Motivo(metrica)));
}

// ---------- Portão de qualidade ----------
// Métrica com erro também reprova. Avaliador que falhou (juiz fora do ar, parâmetro rejeitado)
// vira um diagnóstico silencioso no resultado; aqui ele quebra o build.

Console.WriteLine();
Console.WriteLine($"{"Caso",-50} {"Métrica",-24} {"Resultado",-9} Motivo");
Console.WriteLine(new string('-', 140));
foreach (var (caso, metrica, situacao, motivo) in linhas)
    Console.WriteLine($"{Cortar(caso, 50),-50} {Cortar(metrica, 24),-24} {situacao,-9} {Cortar(motivo, 55)}");

var reprovadas = linhas.Count(l => l.Resultado != "ok");
Console.WriteLine();
Console.WriteLine(reprovadas == 0
    ? $"{casos.Count} casos, {linhas.Count} métricas, todas aprovadas. Resultados em {pastaResultados}"
    : $"{reprovadas} de {linhas.Count} métricas reprovadas ou com erro. Resultados em {pastaResultados}");
return reprovadas == 0 ? 0 : 1;

static string Situacao(EvaluationMetric metrica) =>
    metrica.ContainsDiagnostics(d => d.Severity == EvaluationDiagnosticSeverity.Error) ? "ERRO"
    : metrica.Interpretation is null ? "sem nota"
    : metrica.Interpretation.Failed ? "FALHOU"
    : "ok";

static string Motivo(EvaluationMetric metrica) =>
    metrica.Diagnostics?.FirstOrDefault(d => d.Severity == EvaluationDiagnosticSeverity.Error)?.Message
    ?? metrica.Interpretation?.Reason
    ?? metrica.Reason
    ?? "";

static string Cortar(string texto, int tamanho)
{
    texto = texto.ReplaceLineEndings(" ");
    return texto.Length <= tamanho ? texto : texto[..(tamanho - 1)] + "…";
}

static string? Variavel(string nome) =>
    Environment.GetEnvironmentVariable(nome) is { Length: > 0 } valor ? valor : null;

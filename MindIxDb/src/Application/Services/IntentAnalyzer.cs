using System.Text.Json;
using Microsoft.Extensions.Logging;
using MindIxDb.Application.Orchestration;

public class IntentAnalyzer : IIntentAnalyzer
{
    private readonly IAiProviderFactory _aiFactory;
    private readonly ILogger<IntentAnalyzer> _logger;

    public IntentAnalyzer(IAiProviderFactory aiFactory, ILogger<IntentAnalyzer> logger)
    {
        _aiFactory = aiFactory;
        _logger = logger;
    }

    public async Task<StructuredIntent> AnalyzeAsync(
        string userQuestion,
        string? chatContext,
        string schemaDescription,
        CancellationToken ct)
    {
        _logger.LogDebug("Analyzing intent for question: {Question}", Truncate(userQuestion, 200));

        var contextBlock = string.IsNullOrWhiteSpace(chatContext)
            ? string.Empty
            : $"КОНТЕКСТ ДИАЛОГА:\n{chatContext}\n\n";

        var prompt = $$$"""
                                              Проанализируй намерение пользователя и верни СТРОГО JSON без текста вне JSON.

                                              {contextBlock}ДОСТУПНАЯ СХЕМА БД:
                                              {schemaDescription}

                                              ВОПРОС ПОЛЬЗОВАТЕЛЯ:
                                              {userQuestion}

                                              Верни JSON по схеме:
                                              {{
                                                  "type": "data_query|comparison|trend_analysis|aggregation|explanation|general_question",
                                "metric": "название метрики которую ищет пользователь или null",
                                "groupBy": "по чему группировать данные или null",
                                "timePeriod": "временной период если указан или null",
                                "parameters": {{}},
                                "ambiguities": ["список неоднозначностей в вопросе, если есть"],
                                "confidence": "0.0-1.0",
                                "reasoning": "краткое объяснение почему так решил"
                                    }

                        Правила:
                        - confidence < 0.7 если вопрос неоднозначен или не хватает данных в схеме
                        - ambiguities содержит конкретные вопросы для уточнения
                        - type=general_question если вопрос не требует SQL (приветствие, мета-вопрос)
                        - Проверь что запрашиваемые данные есть в схеме
                        """;


        var provider = _aiFactory.GetProvider(AiModel.Gpt41Mini);
        var raw = await provider.GenerateAnswerAsync(prompt, ct);

        try
        {
            var intent = JsonSerializer.Deserialize<StructuredIntent>(raw, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });

            if (intent != null)
            {
                _logger.LogInformation(
                    "Intent analyzed: type={Type}, confidence={Confidence}, ambiguities={Count}",
                    intent.Type, intent.Confidence, intent.Ambiguities.Count);
                return intent;
            }
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Failed to parse intent JSON, falling back to default intent");
        }

        // Fallback: treat as generic data query with full confidence
        return new StructuredIntent
        {
            Type = "data_query",
            Confidence = 0.8,
            Reasoning = "Fallback: could not parse AI intent response"
        };
    }

    private static string Truncate(string value, int maxLength)
        => value.Length <= maxLength ? value : value[..maxLength] + "...";
}

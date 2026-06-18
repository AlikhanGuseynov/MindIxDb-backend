namespace MindIxDb.Evals.Core.Harness;

/// <summary>
/// Настраиваемая поверхность агента, которую разрешено менять циклу авто-улучшения.
/// Сейчас это intro/guidance промпта (через декоратор PromptBuilder) и параметры рантайма.
/// Архитектуру и SQL-guard цикл НЕ трогает.
/// </summary>
public sealed class PromptVariant
{
    public string Id { get; init; } = "baseline";

    /// <summary>
    /// Переопределение BuildIntro(). null — использовать оригинальный intro из PromptBuilder.
    /// Это и есть основной «рычаг» оптимизации промпта.
    /// </summary>
    public string? IntroOverride { get; init; }

    public static PromptVariant Baseline { get; } = new() { Id = "baseline" };

    public PromptVariant WithIntro(string id, string intro) => new()
    {
        Id = id,
        IntroOverride = intro
    };
}

namespace MindIxDb.Application.Agent.Context;

/// <summary>
/// Обрезка того, что уходит в историю.
///
/// Работает до записи, а не при отправке: если полный результат один раз попал
/// в историю, он поедет в модель на каждой последующей итерации. Для агента над
/// базой это главный источник расхода — SELECT на 10 000 строк, оставшийся
/// в контексте навсегда.
/// </summary>
public static class OutputTruncator
{
    public const int DefaultMaxChars = 4_000;

    private const string Marker = "\n… [обрезано: показано {0} из {1} символов]";

    public static (string Text, bool Truncated) Truncate(string text, int maxChars = DefaultMaxChars)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= maxChars)
            return (text, false);

        // Хвост часто информативнее середины (итоги, последние строки),
        // поэтому сохраняем начало и конец, вырезая середину.
        var headLength = (int)(maxChars * 0.7);
        var tailLength = maxChars - headLength;

        var head = text[..headLength];
        var tail = text[^tailLength..];
        var marker = string.Format(Marker, maxChars, text.Length);

        return (head + marker + "\n" + tail, true);
    }
}

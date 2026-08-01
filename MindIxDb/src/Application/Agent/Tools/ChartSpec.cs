using System.Text.Json.Serialization;

// Глобальное пространство имён — как было в BuildChartHandler.cs, откуда эти типы
// сюда переехали. Вынесены отдельно, чтобы пережить удаление старого хендлера:
// формат уже потребляется фронтом и менять его незачем.

/// <summary>
/// Нейтральный дескриптор графика: данные + кодировка осей.
/// Это НЕ готовый option ECharts — перевод в него делает фронт.
/// </summary>
public sealed class ChartSpec
{
    [JsonPropertyName("library")]
    public string Library { get; init; } = "echarts";

    [JsonPropertyName("chartType")]
    public string ChartType { get; init; } = "line";

    [JsonPropertyName("dataset")]
    public ChartDataset Dataset { get; init; } = new();

    [JsonPropertyName("encoding")]
    public ChartEncoding Encoding { get; init; } = new();

    [JsonPropertyName("options")]
    public object? Options { get; init; }
}

public sealed class ChartDataset
{
    [JsonPropertyName("columns")]
    public List<string> Columns { get; init; } = new();

    [JsonPropertyName("rows")]
    public List<object?[]> Rows { get; init; } = new();
}

public sealed class ChartEncoding
{
    [JsonPropertyName("x")]
    public string X { get; init; } = string.Empty;

    [JsonPropertyName("y")]
    public string[] Y { get; init; } = Array.Empty<string>();

    [JsonPropertyName("series")]
    public string? Series { get; init; }
}

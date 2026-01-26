using System.Text.Json;
using Xunit;

public class TableDataCompactorTests
{
    [Fact]
    public void CompactForAi_UsesPreviewAndTruncatesCells()
    {
        var rows = Enumerable.Range(1, 12)
            .Select(i => new object?[] { $"row-{i}", new string('a', 20) })
            .ToArray();

        var tableJson = JsonSerializer.Serialize(new
        {
            columns = new[] { "id", "note" },
            rows,
            rowCount = rows.Length,
            truncated = false
        });

        var compacted = TableDataCompactor.CompactForAi(tableJson, previewRows: 10, maxCharsPerCell: 5);
        var json = JsonSerializer.Serialize(compacted);
        using var doc = JsonDocument.Parse(json);

        var root = doc.RootElement;
        Assert.Equal("table", root.GetProperty("kind").GetString());
        Assert.Equal(10, root.GetProperty("preview").GetArrayLength());
        Assert.Equal(12, root.GetProperty("rowCount").GetInt32());
        Assert.False(root.GetProperty("truncated").GetBoolean());

        var firstNote = root.GetProperty("preview")[0][1].GetString();
        Assert.Equal("aaaaa…", firstNote);
        Assert.DoesNotContain("row-11", json);
    }

    [Fact]
    public void CompactForAi_TruncatesLargeStrings()
    {
        var large = new string('x', 4100);
        var compacted = TableDataCompactor.CompactForAi(large);

        Assert.IsType<string>(compacted);
        var text = (string)compacted!;
        Assert.EndsWith("…", text);
        Assert.True(text.Length <= 4001);
    }
}

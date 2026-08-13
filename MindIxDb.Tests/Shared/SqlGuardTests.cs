using MindIxDb.Shared.Utils;

namespace MindIxDb.Tests.Shared;

public class SqlGuardTests
{
    [Fact]
    public void Limit_is_appended_when_missing()
    {
        var sql = SqlGuard.EnsureSelectWithLimit("SELECT * FROM orders", 200);

        Assert.Equal("SELECT * FROM orders\nLIMIT 200", sql);
    }

    /// <summary>
    /// Модель регулярно завершает запрос точкой с запятой. Раньше LIMIT дописывался
    /// после неё и становился отдельным выражением батча — Postgres отвечал
    /// «syntax error at or near "LIMIT" POSITION: 1».
    /// </summary>
    [Fact]
    public void Trailing_semicolon_does_not_split_limit_into_second_statement()
    {
        var sql = SqlGuard.EnsureSelectWithLimit("SELECT * FROM orders;", 200);

        Assert.Equal("SELECT * FROM orders\nLIMIT 200", sql);
        Assert.DoesNotContain(";", sql);
    }

    [Fact]
    public void Trailing_whitespace_and_semicolons_are_trimmed()
    {
        var sql = SqlGuard.EnsureSelectWithLimit("SELECT 1 ;  \r\n", 50);

        Assert.Equal("SELECT 1\nLIMIT 50", sql);
    }

    [Fact]
    public void Existing_limit_is_kept_and_terminator_removed()
    {
        var sql = SqlGuard.EnsureSelectWithLimit("SELECT * FROM orders LIMIT 10;", 200);

        Assert.Equal("SELECT * FROM orders LIMIT 10", sql);
    }

    [Fact]
    public void Real_statement_after_semicolon_is_still_rejected()
    {
        Assert.Throws<InvalidOperationException>(() =>
            SqlGuard.EnsureSelectWithLimit("SELECT 1; SELECT 2", 200));
    }

    [Theory]
    [InlineData("DELETE FROM orders")]
    [InlineData("UPDATE orders SET total = 0")]
    public void Dml_is_rejected(string statement)
    {
        Assert.Throws<InvalidOperationException>(() => SqlGuard.EnsureSelectWithLimit(statement, 200));
    }
}

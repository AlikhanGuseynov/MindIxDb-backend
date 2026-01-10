using System.Text.RegularExpressions;

namespace MindIxDb.Shared.Utils;

public static class SqlGuard
{
    private static readonly Regex SelectOnly = new(@"^\s*(SELECT|WITH)\b", RegexOptions.IgnoreCase | RegexOptions.Singleline);

    private static readonly Regex Forbidden = new(@"\b(UPDATE|DELETE|INSERT|ALTER|DROP|TRUNCATE|MERGE|COPY)\b",
        RegexOptions.IgnoreCase);

    private static readonly Regex MultiStmt = new(@";\s*\S", RegexOptions.Singleline);

    public static string EnsureSelectWithLimit(string sql, int limit)
    {
        if (string.IsNullOrWhiteSpace(sql)) throw new ArgumentException("SQL is empty");
        if (!SelectOnly.IsMatch(sql)) throw new InvalidOperationException("Только SELECT разрешён");
        if (Forbidden.IsMatch(sql)) throw new InvalidOperationException("Запрещённый оператор в SQL");
        if (MultiStmt.IsMatch(sql)) throw new InvalidOperationException("Несколько выражений запрещено");

        // Примитивная вставка LIMIT, если его нет
        if (!Regex.IsMatch(sql, @"\bLIMIT\s+\d+\b", RegexOptions.IgnoreCase))
            sql = $"{sql.TrimEnd()}\nLIMIT {limit}";

        return sql;
    }
}

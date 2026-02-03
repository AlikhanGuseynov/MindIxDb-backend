using System.Text.RegularExpressions;

public class EmailTemplateRenderer : IEmailTemplateRenderer
{
    private static readonly Regex TokenRegex = new(@"{{([A-Z0-9_]+)}}", RegexOptions.Compiled);

    public string Render(string templateHtml, Dictionary<string, string> tokens)
    {
        if (string.IsNullOrWhiteSpace(templateHtml))
        {
            throw new ValidationException("Template content is required.");
        }

        if (tokens is null)
        {
            throw new ValidationException("Template tokens are required.");
        }

        var missingTokens = TokenRegex.Matches(templateHtml)
            .Select(match => match.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .Where(token => !tokens.ContainsKey(token))
            .ToList();

        if (missingTokens.Count > 0)
        {
            throw new ValidationException($"Missing template tokens: {string.Join(", ", missingTokens)}");
        }

        return TokenRegex.Replace(templateHtml, match =>
        {
            var key = match.Groups[1].Value;
            return tokens.TryGetValue(key, out var value) ? value : match.Value;
        });
    }
}

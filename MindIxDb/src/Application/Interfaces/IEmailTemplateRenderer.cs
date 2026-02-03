public interface IEmailTemplateRenderer
{
    string Render(string templateHtml, Dictionary<string, string> tokens);
}

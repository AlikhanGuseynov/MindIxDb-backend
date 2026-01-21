namespace MindIxDb.Application.DTOs;

public class UpdateTextWidgetReqDto
{
    public string? Title { get; set; }
    public string TextHtml { get; set; } = default!;
}

namespace MindIxDb.Application.DTOs;

public class UpdateLayoutItemReqDto
{
    public string WidgetId { get; set; } = default!;
    public int X { get; set; }
    public int Y { get; set; }
    public int W { get; set; }
    public int H { get; set; }
}

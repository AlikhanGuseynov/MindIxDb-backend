namespace MindIxDb.Application.DTOs;

public class UpdateLayoutBatchReqDto
{
    public List<UpdateLayoutItemReqDto> Items { get; set; } = new();
}

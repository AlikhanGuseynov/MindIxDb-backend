public class MessageResDto
{
    public Guid Id { get; set; }
    public Guid? SenderId { get; set; }
    public string Question { get; set; } = string.Empty;
    public string? Answer { get; set; }
    public DateTime CreatedAt { get; set; }
    public MessageStatus Status { get; set; }
    public string? ErrorMessage { get; set; }
}
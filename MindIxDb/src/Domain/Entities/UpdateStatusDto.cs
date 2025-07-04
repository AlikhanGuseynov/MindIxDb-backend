public class UpdateStatusDto
{
    public Guid MessageId { get; set; }
    public string Status { get; set; } = null!;
    public string? Detail { get; set; } // необязательное описание (например: "выполняем SQL")
    public DateTime? UpdatedAt { get; set; }
}
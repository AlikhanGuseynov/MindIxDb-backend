using System.ComponentModel.DataAnnotations;

public class EmailTestReqDto
{
    [Required]
    [EmailAddress]
    public string To { get; set; } = string.Empty;
}

using System.ComponentModel.DataAnnotations;

public class UpdateMyProfileReqDto
{
    [MinLength(2)]
    [MaxLength(50)]
    public string? Name { get; set; }

    [MinLength(2)]
    [MaxLength(50)]
    public string? Surname { get; set; }

    [MaxLength(64)]
    public string? Timezone { get; set; }

    [MaxLength(64)]
    public string? Language { get; set; }

    [MaxLength(64)]
    [RegularExpression("(?i)^(light|dark|system)$", ErrorMessage = "UiTheme must be light, dark, or system.")]
    public string? UiTheme { get; set; }

    [MaxLength(100)]
    public string? JobTitle { get; set; }

    [MaxLength(100)]
    public string? Company { get; set; }

    [MaxLength(500)]
    public string? Bio { get; set; }
}

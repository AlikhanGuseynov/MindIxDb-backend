using System.ComponentModel.DataAnnotations;

public class VerifyResetCodeReqDto
{
    [Required(ErrorMessage = "Email обязателен")]
    [EmailAddress(ErrorMessage = "Некорректный email")]
    public string Email { get; set; } = null!;

    [Required(ErrorMessage = "Код обязателен")]
    [MinLength(6, ErrorMessage = "Код должен быть длиной 6 символов")]
    [MaxLength(6, ErrorMessage = "Код должен быть длиной 6 символов")]
    public string Code { get; set; } = null!;
}

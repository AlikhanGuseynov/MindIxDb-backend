using System.ComponentModel.DataAnnotations;

public class ResetPasswordByCodeReqDto
{
    [Required(ErrorMessage = "Email обязателен")]
    [EmailAddress(ErrorMessage = "Некорректный email")]
    public string Email { get; set; } = null!;

    [Required(ErrorMessage = "Код обязателен")]
    [MinLength(6, ErrorMessage = "Код должен быть длиной 6 символов")]
    [MaxLength(6, ErrorMessage = "Код должен быть длиной 6 символов")]
    public string Code { get; set; } = null!;

    [Required(ErrorMessage = "Новый пароль обязателен")]
    [MinLength(8, ErrorMessage = "Пароль должен быть не короче 8 символов")]
    public string NewPassword { get; set; } = null!;
}

using System.ComponentModel.DataAnnotations;

public class UpdatePasswordReqDto
{
    [Required(ErrorMessage = "Email обязателен")]
    [EmailAddress(ErrorMessage = "Некорректный email")]
    public string Email { get; set; } = null!;

    [Required(ErrorMessage = "Текущий пароль обязателен")]
    public string OldPassword { get; set; } = null!;

    [Required(ErrorMessage = "Новый пароль обязателен")]
    [MinLength(8, ErrorMessage = "Пароль должен быть не короче 8 символов")]
    public string NewPassword { get; set; } = null!;
}

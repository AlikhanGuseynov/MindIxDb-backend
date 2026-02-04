using System.ComponentModel.DataAnnotations;

public class LoginReqDto
{
    [Required(ErrorMessage = "Email обязателен")]
    [EmailAddress(ErrorMessage = "Некорректный email")]
    public string Email { get; set; } = null!;

    [Required(ErrorMessage = "Пароль обязателен")]
    [MinLength(6, ErrorMessage = "Пароль должен быть не короче 6 символов")]
    public string Password { get; set; } = null!;
}

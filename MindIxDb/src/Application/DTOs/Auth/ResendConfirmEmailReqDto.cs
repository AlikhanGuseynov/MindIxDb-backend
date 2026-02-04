using System.ComponentModel.DataAnnotations;

public class ResendConfirmEmailReqDto
{
    [Required(ErrorMessage = "Email обязателен")]
    [EmailAddress(ErrorMessage = "Некорректный email")]
    public string Email { get; set; } = null!;
}

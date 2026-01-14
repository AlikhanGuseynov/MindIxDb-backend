using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;

public class UploadMyAvatarReqDto
{
    [Required]
    public IFormFile File { get; set; } = null!;
}

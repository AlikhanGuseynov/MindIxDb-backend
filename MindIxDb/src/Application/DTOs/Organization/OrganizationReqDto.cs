using System.ComponentModel.DataAnnotations;

public class OrganizationReqDto
{
    [Required(ErrorMessage = "Название обязательно")]
    [MinLength(3, ErrorMessage = "Название слишком короткое")]
    public string Name { get; set; } = default!;
    
    [Required(ErrorMessage = "Desc обязательно")]
    [MinLength(3, ErrorMessage = "Desc слишком короткое")]
    public string Description { get; set; } = default!;
}
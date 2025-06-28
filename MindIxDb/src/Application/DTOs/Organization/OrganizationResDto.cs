public class OrganizationResDto
{
    public string Id { get; set; } = default!; 
    public string Name { get; set; } = default!;
    public string Description { get; set; } = default!;
    public List<OrganizationMemberResDto> Members { get; set; } = new();
}
public class Organization
{
    public long Id { get; set; }
    public string Name { get; set; } = default!;
    
    public string Description { get; set; } = default!;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public Guid CreatedById { get; set; }
    public User CreatedBy { get; set; } = default!;
    public ICollection<OrganizationMember> Members { get; set; } = new List<OrganizationMember>();
}
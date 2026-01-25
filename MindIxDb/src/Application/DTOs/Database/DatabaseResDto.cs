public class DatabaseResDto
{
    public string Id { get; set; } // HashId
    public string Name { get; set; }
    public DatabaseType Type { get; set; }
    public int SavedScriptsCount { get; set; }
    public DateTime SchemaUpdatedAt { get; set; }
    public int TablesCount { get; set; }
    public int SubscriptionsCount { get; set; }
}

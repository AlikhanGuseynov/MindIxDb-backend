public class DatabaseResDto
{
    public string Id { get; set; } // HashId
    public string Name { get; set; }
    public DatabaseType Type { get; set; }
    public string Host { get; set; }
    public int Port { get; set; }
    public string Username { get; set; }
    public string DatabaseName { get; set; }
}
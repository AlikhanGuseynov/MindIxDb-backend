public class CreateDatabaseReqDto
{
    public string Name { get; set; }
    public DatabaseType Type { get; set; }
    public string Host { get; set; }
    public int Port { get; set; }
    public string Username { get; set; }
    public string Password { get; set; } // не шифруем здесь
    public string DatabaseName { get; set; }
}
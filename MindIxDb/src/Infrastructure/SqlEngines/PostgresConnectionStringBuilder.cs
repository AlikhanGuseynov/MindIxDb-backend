public class PostgresConnectionStringBuilder : IConnectionStringBuilder
{
    public string Build(Database db, string password)
    {
        return
            $"Host={db.Host};Port={db.Port};Username={db.Username};Password={password};Database={db.DatabaseName};SSL Mode=Disable;";
    }
}
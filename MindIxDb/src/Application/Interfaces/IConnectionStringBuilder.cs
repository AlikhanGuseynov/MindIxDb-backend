public interface IConnectionStringBuilder
{
    string Build(Database db, string decryptedPassword);
}
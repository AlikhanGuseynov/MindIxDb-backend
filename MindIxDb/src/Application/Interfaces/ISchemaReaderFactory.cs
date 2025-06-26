public interface ISchemaReaderFactory
{
    ISchemaReader GetReader(DatabaseType type);
}
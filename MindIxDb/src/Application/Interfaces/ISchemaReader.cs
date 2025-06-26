public interface ISchemaReader
{
    Task<List<TableSchemaDto>> ReadSchemaAsync(CreateDatabaseReqDto dto);
}
using mindixdb.Infrastructure.DbContexts;

public class ColumnRepository : GenericRepository<Column>, IColumnRepository
{
    public ColumnRepository(AppDbContext context) : base(context)
    {
    }
}
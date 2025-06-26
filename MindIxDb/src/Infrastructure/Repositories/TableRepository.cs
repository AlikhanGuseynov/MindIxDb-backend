using mindixdb.Infrastructure.DbContexts;

public class TableRepository : GenericRepository<Table>, ITableRepository
{
    public TableRepository(AppDbContext context) : base(context)
    {
    }
}
using Microsoft.EntityFrameworkCore;
using mindixdb.Infrastructure.DbContexts;

public class GenericRepository<T> : IGenericRepository<T> where T : class
{
    private readonly AppDbContext _context;
    private readonly DbSet<T> _dbSet;

    public GenericRepository(AppDbContext context)
    {
        _context = context;
        _dbSet = context.Set<T>();
    }

    public Task<T?> GetByIdAsync(long id) => _dbSet.FindAsync(id).AsTask();

    public IQueryable<T> Query() => _dbSet.AsQueryable();

    public Task AddAsync(T entity) => _dbSet.AddAsync(entity).AsTask();

    public void Remove(T entity) => _dbSet.Remove(entity);

    public Task SaveChangesAsync() => _context.SaveChangesAsync();
}
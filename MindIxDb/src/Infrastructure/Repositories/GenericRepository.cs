using System.Linq.Expressions;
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

    public Task<T?> GetByIdAsync(long id)
    {
        return _dbSet.FindAsync(id).AsTask();
    }

    public IQueryable<T> Query()
    {
        return _dbSet.AsQueryable();
    }

    public Task AddAsync(T entity)
    {
        return _dbSet.AddAsync(entity).AsTask();
    }

    public void Remove(T entity)
    {
        _dbSet.Remove(entity);
    }

    public Task SaveChangesAsync()
    {
        return _context.SaveChangesAsync();
    }
    
    public async Task<bool> ExistsAsync(Expression<Func<T, bool>> predicate)
    {
        return await _context.Set<T>().AnyAsync(predicate);
    }

}
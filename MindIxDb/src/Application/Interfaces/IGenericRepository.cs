using System.Linq.Expressions;

public interface IGenericRepository<T> where T : class
{
    Task<T?> GetByIdAsync(long id);
    IQueryable<T> Query();
    Task AddAsync(T entity);
    void Remove(T entity);
    Task SaveChangesAsync();
    Task<bool> ExistsAsync(Expression<Func<T, bool>> predicate);

}
public interface IGenericRepository<T> where T : class
{
    Task<T?> GetByIdAsync(long id);
    IQueryable<T> Query();
    Task AddAsync(T entity);
    void Remove(T entity);
    Task SaveChangesAsync();
}
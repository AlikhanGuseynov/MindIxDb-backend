using Microsoft.EntityFrameworkCore;
using mindixdb.Infrastructure.DbContexts;

namespace mindixdb.Infrastructure.SqlEngines;

public class SqlExecutor : ISqlExecutor
{
    private readonly AppDbContext _db;
    private readonly IPasswordEncryptor _encryptor;
    private readonly IConnectionStringBuilderFactory _builderFactory;

    public SqlExecutor(AppDbContext db, IPasswordEncryptor encryptor, IConnectionStringBuilderFactory builderFactory)
    {
        _db = db;
        _encryptor = encryptor;
        _builderFactory = builderFactory;
    }

    public async Task<string> ExecuteAsync(long databaseId, string sql)
    {
        var dbEntity = await _db.Databases
                           .AsNoTracking()
                           .FirstOrDefaultAsync(d => d.Id == databaseId)
                       ?? throw new Exception("База данных не найдена");

        var password = _encryptor.Decrypt(dbEntity.PasswordEncrypted);

        var builder = _builderFactory.GetBuilder(dbEntity.Type);
        var engine = _builderFactory.GetEngine(dbEntity.Type);

        var connectionString = builder.Build(dbEntity, password);
        return await engine.ExecuteQueryAsync(connectionString, sql);
    }
}
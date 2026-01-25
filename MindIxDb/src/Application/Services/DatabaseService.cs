using System.Text;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using MySql.Data.MySqlClient;
using Npgsql;
using mindixdb.Infrastructure.DbContexts;

public class DatabaseService : IDatabaseService
{
    private readonly IAccessGuard _accessGuard;
    private readonly IHashIdEncoder _hash;
    private readonly IGenericRepository<Database> _repo;
    private readonly ISchemaReaderFactory _schemaReaderFactory;
    private readonly IGenericRepository<SavedScript> _scriptRepo;
    private readonly ITableRepository _tableRepo;
    private readonly AppDbContext _dbContext;

    public DatabaseService(
        IGenericRepository<Database> repo,
        IGenericRepository<SavedScript> scriptRepo,
        IAccessGuard accessGuard,
        IHashIdEncoder hash,
        ISchemaReaderFactory schema,
        ITableRepository tableRepo,
        AppDbContext dbContext
    )
    {
        _repo = repo;
        _scriptRepo = scriptRepo;
        _accessGuard = accessGuard;
        _hash = hash;
        _schemaReaderFactory = schema;
        _tableRepo = tableRepo;
        _dbContext = dbContext;
    }

    public async Task<DatabaseResDto> CreateAsync(long projectId, CreateDatabaseReqDto dto, Guid userId)
    {
        await _accessGuard.EnsureProjectAccess(projectId, userId);

        var nameExists = await _repo.Query().AnyAsync(x =>
            x.ProjectId == projectId &&
            x.Name.ToLower() == dto.Name.ToLower());

        if (nameExists)
            throw new CustomException(ErrorCode.DatabaseNameAlreadyExists);

        var connectionExists = await _repo.Query().AnyAsync(x =>
            x.ProjectId == projectId &&
            x.Host == dto.Host &&
            x.Port == dto.Port &&
            x.Username == dto.Username &&
            x.DatabaseName == dto.DatabaseName);

        if (connectionExists)
            throw new CustomException(ErrorCode.DatabaseAlreadyExists);

        var db = new Database
        {
            ProjectId = projectId,
            Name = dto.Name,
            Type = dto.Type,
            Host = dto.Host,
            Port = dto.Port,
            Username = dto.Username,
            PasswordEncrypted = Encrypt(dto.Password),
            DatabaseName = dto.DatabaseName,
            CreatedAt = DateTime.UtcNow,
            CreatedById = userId
        };

        await _repo.AddAsync(db);
        await _repo.SaveChangesAsync();

        // 1. Считываем схему
        var reader = _schemaReaderFactory.GetReader(dto.Type); // например, PostgreSQL
        var schema = await reader.ReadSchemaAsync(dto); // возвращает List<TableSchemaDto>

        // 2. Сохраняем таблицы и колонки
        foreach (var t in schema)
        {
            var table = new Table
            {
                DatabaseId = db.Id,
                Name = t.Name,
                DisplayName = t.DisplayName,
                Description = t.Description,
                Columns = t.Columns.Select(c => new Column
                {
                    Name = c.Name,
                    DisplayName = c.DisplayName,
                    Type = c.Type,
                    Description = c.Description,
                    IsPrimaryKey = c.IsPrimaryKey,
                    IsForeignKey = c.IsForeignKey,
                    ReferenceTableId = c.ReferenceTableId,
                    ReferenceColumnId = c.ReferenceColumnId
                }).ToList()
            };

            await _tableRepo.AddAsync(table);
        }

        await _repo.SaveChangesAsync();

        await CreateInitialSchemaVersionAsync(db, userId);

        return ToDto(db, schema.Count, 0); // ToDto должен мапить и таблицы
    }


    public async Task<IEnumerable<DatabaseResDto>> GetAllAsync(long projectId, Guid userId)
    {
        await _accessGuard.EnsureProjectAccess(projectId, userId);
        var savedScriptsCount = await _scriptRepo.Query()
            .Where(s => s.ProjectId == projectId)
            .CountAsync();
        var list = await _repo.Query()
            .Where(x => x.ProjectId == projectId)
            .ToListAsync();
        var dbIds = list.Select(db => db.Id).ToList();
        var tableCounts = await _tableRepo.Query()
            .Where(t => dbIds.Contains(t.DatabaseId))
            .GroupBy(t => t.DatabaseId)
            .Select(g => new { DatabaseId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.DatabaseId, x => x.Count);
        var subscriptionCounts = await _dbContext.Subscriptions
            .Where(s => dbIds.Contains(s.DatabaseId))
            .GroupBy(s => s.DatabaseId)
            .Select(g => new { DatabaseId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.DatabaseId, x => x.Count);
        return list.Select(db => new DatabaseResDto
        {
            Id = _hash.Encode(db.Id),
            Name = db.Name,
            Type = db.Type,
            SavedScriptsCount = savedScriptsCount,
            SchemaUpdatedAt = db.CreatedAt,
            TablesCount = tableCounts.GetValueOrDefault(db.Id),
            SubscriptionsCount = subscriptionCounts.GetValueOrDefault(db.Id)
        });
    }

    public async Task<DatabaseResDto> GetAsync(long projectId, long databaseId, Guid userId)
    {
        await _accessGuard.EnsureProjectAccess(projectId, userId);
        var db = await _repo.GetByIdAsync(databaseId) ?? throw new CustomException(ErrorCode.DatabaseNotFound);
        var tablesCount = await _tableRepo.Query().CountAsync(t => t.DatabaseId == databaseId);
        var subscriptionsCount = await _dbContext.Subscriptions.CountAsync(s => s.DatabaseId == databaseId);
        return ToDto(db, tablesCount, subscriptionsCount);
    }

    public async Task UpdateAsync(long projectId, long databaseId, UpdateDatabaseReqDto dto, Guid userId)
    {
        await _accessGuard.EnsureProjectAccess(projectId, userId);
        var db = await _repo.GetByIdAsync(databaseId) ?? throw new CustomException(ErrorCode.DatabaseNotFound);

        db.Name = dto.Name;
        db.Type = dto.Type;
        db.Host = dto.Host;
        db.Port = dto.Port;
        db.Username = dto.Username;
        db.PasswordEncrypted = Encrypt(dto.Password);
        db.DatabaseName = dto.DatabaseName;

        await _repo.SaveChangesAsync();
    }

    public async Task DeleteAsync(long projectId, long databaseId, Guid userId)
    {
        await _accessGuard.EnsureProjectAccess(projectId, userId);
        var db = await _repo.GetByIdAsync(databaseId) ?? throw new CustomException(ErrorCode.DatabaseNotFound);

        _repo.Remove(db);
        await _repo.SaveChangesAsync();
    }

    public async Task<bool> TestConnectionAsync(CreateDatabaseReqDto dto)
    {
        var connectionString = dto.Type switch
        {
            DatabaseType.PostgreSql =>
                $"Host={dto.Host};Port={dto.Port};Username={dto.Username};Password={dto.Password};Database={dto.DatabaseName}",
            DatabaseType.MySql =>
                $"Server={dto.Host};Port={dto.Port};Uid={dto.Username};Pwd={dto.Password};Database={dto.DatabaseName}",
            DatabaseType.Mssql =>
                $"Server={dto.Host},{dto.Port};User ID={dto.Username};Password={dto.Password};Database={dto.DatabaseName};TrustServerCertificate=True",
            _ => throw new CustomException(ErrorCode.UnknownDatabaseType)
        };

        try
        {
            switch (dto.Type)
            {
                case DatabaseType.PostgreSql:
                    await using (var conn = new NpgsqlConnection(connectionString))
                    {
                        await conn.OpenAsync();
                        return true;
                    }
                case DatabaseType.MySql:
                    await using (var conn = new MySqlConnection(connectionString))
                    {
                        await conn.OpenAsync();
                        return true;
                    }
                case DatabaseType.Mssql:
                    await using (var conn = new SqlConnection(connectionString))
                    {
                        await conn.OpenAsync();
                        return true;
                    }
                default:
                    return false;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex.Message);
            return false;
        }
    }

    public async Task<List<TableSchemaDto>> GetSchemaAsync(long projectId, long databaseId, Guid userId)
    {
        // 1. Проверяем доступ
        await _accessGuard.EnsureProjectAccess(projectId, userId);

        // 2. Получаем вместе с Tables и Columns
        var db = await _repo.Query()
                     .Where(d => d.Id == databaseId)
                     .Include(d => d.Tables)
                     .ThenInclude(t => t.Columns)
                     .FirstOrDefaultAsync()
                 ?? throw new CustomException(ErrorCode.DatabaseNotFound);

        // 3. Мапим в DTO
        var result = db.Tables
            .Select(t => new TableSchemaDto
            {
                Id = t.Id,
                Name = t.Name,
                DisplayName = t.DisplayName,
                Description = t.Description,
                Columns = t.Columns.Select(c => new ColumnSchemaDto
                {
                    Id = c.Id,
                    Name = c.Name,
                    DisplayName = c.DisplayName,
                    Type = c.Type,
                    Description = c.Description,
                    IsPrimaryKey = c.IsPrimaryKey,
                    IsForeignKey = c.IsForeignKey,
                    ReferenceTableId = c.ReferenceTableId,
                    ReferenceColumnId = c.ReferenceColumnId
                }).ToList()
            })
            .ToList();

        return result;
    }

    public async Task<List<TableSchemaForPromptDto>> GetSchemaForPromptAsync(long projectId, long databaseId,
        Guid userId)
    {
        // 1. Проверяем доступ
        await _accessGuard.EnsureProjectAccess(projectId, userId);

        // 2. Получаем вместе с Tables и Columns
        var db = await _repo.Query()
                     .Where(d => d.Id == databaseId)
                     .Include(d => d.Tables)
                     .ThenInclude(t => t.Columns)
                     .FirstOrDefaultAsync()
                 ?? throw new CustomException(ErrorCode.DatabaseNotFound);

        // 3. Мапим в DTO
        var result = db.Tables
            .Select(t => new TableSchemaForPromptDto
            {
                Id = t.Id,
                Name = t.Name,
                DisplayName = t.DisplayName,
                Description = t.Description,
                Columns = t.Columns.Select(c =>
                {
                    var refTable = db.Tables.FirstOrDefault(rt => rt.Id == c.ReferenceTableId);
                    var refColumn = refTable?.Columns.FirstOrDefault(rc => rc.Id == c.ReferenceColumnId);

                    return new ColumnSchemaForPromptDto
                    {
                        Id = c.Id,
                        Name = c.Name,
                        DisplayName = c.DisplayName,
                        Type = c.Type,
                        Description = c.Description,
                        IsPrimaryKey = c.IsPrimaryKey,
                        IsForeignKey = c.IsForeignKey,
                        ReferenceTableName = refTable?.Name,
                        ReferenceColumnName = refColumn?.Name
                    };
                }).ToList()
            })
            .ToList();


        return result;
    }


    private DatabaseResDto ToDto(Database db, int tablesCount, int subscriptionsCount)
    {
        return new DatabaseResDto
        {
            Id = _hash.Encode(db.Id),
            Name = db.Name,
            Type = db.Type,
            SchemaUpdatedAt = db.CreatedAt,
            TablesCount = tablesCount,
            SubscriptionsCount = subscriptionsCount
        };
    }

    private string Encrypt(string plainText)
    {
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(plainText));
        // упрощённо
    }

// Простой метод расшифровки (обратный Base64)
    private string Decrypt(string encrypted)
    {
        var bytes = Convert.FromBase64String(encrypted);
        return Encoding.UTF8.GetString(bytes);
    }

    private async Task CreateInitialSchemaVersionAsync(Database db, Guid userId)
    {
        var version = new SchemaPublishedVersion
        {
            DatabaseId = db.Id,
            VersionNumber = 1,
            PublishedByUserId = userId,
            PublishedAtUtc = DateTime.UtcNow,
            Comment = "Initial import"
        };

        var tables = await _dbContext.Tables
            .Include(t => t.Columns)
            .Where(t => t.DatabaseId == db.Id)
            .ToListAsync();

        var checkpoints = new List<SchemaEntityCheckpoint>();
        foreach (var table in tables)
        {
                checkpoints.Add(new SchemaEntityCheckpoint
                {
                    DatabaseId = db.Id,
                    VersionNumber = 1,
                    EntityType = nameof(Table),
                    EntityId = table.Id,
                    Field = nameof(Table.DisplayName),
                    ValueJson = System.Text.Json.JsonSerializer.Serialize(table.DisplayName)
                });

                checkpoints.Add(new SchemaEntityCheckpoint
                {
                    DatabaseId = db.Id,
                    VersionNumber = 1,
                    EntityType = nameof(Table),
                    EntityId = table.Id,
                    Field = nameof(Table.Description),
                    ValueJson = System.Text.Json.JsonSerializer.Serialize(table.Description)
                });

            foreach (var column in table.Columns)
            {
                    checkpoints.Add(new SchemaEntityCheckpoint
                    {
                        DatabaseId = db.Id,
                        VersionNumber = 1,
                        EntityType = nameof(Column),
                        EntityId = column.Id,
                        Field = nameof(Column.DisplayName),
                        ValueJson = System.Text.Json.JsonSerializer.Serialize(column.DisplayName)
                    });
                    checkpoints.Add(new SchemaEntityCheckpoint
                    {
                        DatabaseId = db.Id,
                        VersionNumber = 1,
                        EntityType = nameof(Column),
                        EntityId = column.Id,
                        Field = nameof(Column.Description),
                        ValueJson = System.Text.Json.JsonSerializer.Serialize(column.Description)
                    });
                checkpoints.Add(new SchemaEntityCheckpoint
                {
                    DatabaseId = db.Id,
                    VersionNumber = 1,
                    EntityType = nameof(Column),
                    EntityId = column.Id,
                    Field = nameof(Column.ReferenceTableId),
                    ValueJson = System.Text.Json.JsonSerializer.Serialize(column.ReferenceTableId)
                });
                checkpoints.Add(new SchemaEntityCheckpoint
                {
                    DatabaseId = db.Id,
                    VersionNumber = 1,
                    EntityType = nameof(Column),
                    EntityId = column.Id,
                    Field = nameof(Column.ReferenceColumnId),
                    ValueJson = System.Text.Json.JsonSerializer.Serialize(column.ReferenceColumnId)
                });
            }
        }

        _dbContext.SchemaPublishedVersions.Add(version);
        _dbContext.SchemaEntityCheckpoints.AddRange(checkpoints);
        await _dbContext.SaveChangesAsync();
    }
}

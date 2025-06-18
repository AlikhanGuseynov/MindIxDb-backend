using System.Text;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using MySql.Data.MySqlClient;
using Npgsql;

public class DatabaseService : IDatabaseService
{
    private readonly IAccessGuard _accessGuard;
    private readonly IHashIdEncoder _hash;
    private readonly IGenericRepository<Database> _repo;

    public DatabaseService(IGenericRepository<Database> repo, IAccessGuard accessGuard, IHashIdEncoder hash)
    {
        _repo = repo;
        _accessGuard = accessGuard;
        _hash = hash;
    }

    public async Task<DatabaseResDto> CreateAsync(long projectId, CreateDatabaseReqDto dto, Guid userId)
    {
        await _accessGuard.EnsureProjectAccess(projectId, userId);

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

        return ToDto(db);
    }


    public async Task<IEnumerable<DatabaseResDto>> GetAllAsync(long projectId, Guid userId)
    {
        await _accessGuard.EnsureProjectAccess(projectId, userId);
        var list = await _repo.Query()
            .Where(x => x.ProjectId == projectId)
            .ToListAsync();
        return list.Select(ToDto);
    }

    public async Task<DatabaseResDto> GetAsync(long projectId, long databaseId, Guid userId)
    {
        await _accessGuard.EnsureProjectAccess(projectId, userId);
        var db = await _repo.GetByIdAsync(databaseId) ?? throw new CustomException(ErrorCode.DatabaseNotFound);
        return ToDto(db);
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
        catch
        {
            return false;
        }
    }

    private DatabaseResDto ToDto(Database db)
    {
        return new DatabaseResDto
        {
            Id = _hash.Encode(db.Id),
            Name = db.Name,
            Type = db.Type,
            Host = db.Host,
            Port = db.Port,
            Username = db.Username,
            DatabaseName = db.DatabaseName
        };
    }

    private string Encrypt(string plainText)
    {
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(plainText));
        // упрощённо
    }
}
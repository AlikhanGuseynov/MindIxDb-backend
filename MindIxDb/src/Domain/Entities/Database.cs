public class Database
{
    public long Id { get; set; }
    public string Name { get; set; } // Название в интерфейсе
    public DatabaseType Type { get; set; }
    public string Host { get; set; }
    public int Port { get; set; }
    public string Username { get; set; } // Логин для подключения
    public string PasswordEncrypted { get; set; } // Пароль в зашифрованном виде
    public string DatabaseName { get; set; } // Имя БД на сервере
    public DateTime CreatedAt { get; set; }
    public Guid CreatedById { get; set; } // FK на User
    public User CreatedBy { get; set; } // Навигационное свойство
    public long ProjectId { get; set; }
    public Project Project { get; set; } // Навигационное свойство
    public ICollection<Table> Tables { get; set; } = new List<Table>();
}
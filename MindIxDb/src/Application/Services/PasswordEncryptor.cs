using System.Text;

public class PasswordEncryptor : IPasswordEncryptor
{
    public string Decrypt(string encrypted)
    {
        var bytes = Convert.FromBase64String(encrypted);
        return Encoding.UTF8.GetString(bytes);
    }
}
public class PasswordEncryptor : IPasswordEncryptor
{
    public string Decrypt(string encrypted)
    {
        // В реальности: AES, RSA, или сторонняя библиотека
        return encrypted; // ⚠️ временно — как будто не шифруем
    }
}
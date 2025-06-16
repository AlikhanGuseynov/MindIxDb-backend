public interface IHashIdEncoder
{
    string Encode(long id);
    long Decode(string hashId);
}
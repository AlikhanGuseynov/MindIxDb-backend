using HashidsNet;

public class HashIdEncoder : IHashIdEncoder
{
    private readonly Hashids _hashids = new("super-secret-salt", 6);

    public string Encode(long id)
    {
        return _hashids.EncodeLong(id);
    }

    public long Decode(string hashId)
    {
        return _hashids.DecodeLong(hashId).FirstOrDefault();
    }
}
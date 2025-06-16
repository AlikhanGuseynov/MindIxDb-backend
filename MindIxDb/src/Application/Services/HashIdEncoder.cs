using HashidsNet;

public class HashIdEncoder : IHashIdEncoder
{
    private readonly Hashids _hashids = new("super-secret-salt", 6);

    public string Encode(long id) => _hashids.EncodeLong(id);
    public long Decode(string hashId) => _hashids.DecodeLong(hashId).FirstOrDefault();
}
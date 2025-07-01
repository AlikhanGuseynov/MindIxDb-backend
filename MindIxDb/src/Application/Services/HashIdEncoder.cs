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
        var decoded = _hashids.DecodeLong(hashId);
        if (decoded == null || decoded.Length == 0)
            throw new ArgumentException("Invalid hash ID");

        return decoded[0];
    }
}
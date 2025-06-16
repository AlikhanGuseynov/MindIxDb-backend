public class CustomException : Exception
{
    public ErrorCode Code { get; }

    public CustomException(ErrorCode code, string? message = null) 
        : base(message ?? code.ToString())
    {
        Code = code;
    }
}
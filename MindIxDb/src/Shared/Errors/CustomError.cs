namespace MindixDb.Shared.Errors;

public class CustomError
{
    public CustomError(ErrorCode code, string? message = null)
    {
        ErrorCode = (int)code;
        Error = code.ToString();
        Message = message ?? code.ToString();
    }

    public int ErrorCode { get; }
    public string Error { get; }
    public string Message { get; }
}
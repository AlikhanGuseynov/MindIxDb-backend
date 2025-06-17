using MindIxDb.Shared.Errors;

public class CustomException : Exception
{
    public CustomException(ErrorCode code, string? message = null)
    {
        Errors = new List<CustomError> { new(code, message) };
    }

    public CustomException(List<ErrorCode> codes)
    {
        Errors = codes.Select(code => new CustomError(code)).ToList();
    }

    public CustomException(List<CustomError> errors)
    {
        Errors = errors;
    }

    public List<CustomError> Errors { get; }
}
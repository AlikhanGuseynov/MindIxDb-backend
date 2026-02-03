using MindIxDb.Shared.Errors;

public class ValidationException : CustomException
{
    public ValidationException(string message) : base(ErrorCode.CustomText, message)
    {
    }
}

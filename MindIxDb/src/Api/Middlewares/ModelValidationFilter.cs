using Microsoft.AspNetCore.Mvc.Filters;
using MindixDb.Shared.Errors;

namespace MindixDb.Api.Middlewares;

public class ModelValidationFilter : IActionFilter
{
    public void OnActionExecuting(ActionExecutingContext context)
    {
       
        if (!context.ModelState.IsValid)
        {
            var errors = context.ModelState
                .Where(e => e.Value?.Errors?.Count > 0)
                .SelectMany(kvp =>
                    kvp.Value!.Errors.Select(err =>
                        new CustomError(ErrorCode.CustomText, err.ErrorMessage)))
                .ToList();

            throw new CustomException(errors);
        }
    }

    public void OnActionExecuted(ActionExecutedContext context)
    {
    }
}
using FluentValidation;

namespace FoodLoop.Api.Conventions;

/// <summary>
/// Endpoint filter that validates request DTOs using FluentValidation and returns RFC 9457 ValidationProblem responses.
/// </summary>
/// <typeparam name="TRequest">The request model type to validate.</typeparam>
public sealed class ValidationFilter<TRequest> : IEndpointFilter where TRequest : class
{
    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        var validator = context.HttpContext.RequestServices.GetService<IValidator<TRequest>>();
        if (validator is null)
        {
            return await next(context);
        }

        var request = context.Arguments.OfType<TRequest>().FirstOrDefault();
        if (request is null)
        {
            return Results.Problem(
                title: "Request body is required.",
                statusCode: StatusCodes.Status400BadRequest,
                type: "https://httpstatuses.io/400");
        }

        var validationResult = await validator.ValidateAsync(request, context.HttpContext.RequestAborted);
        if (validationResult.IsValid)
        {
            return await next(context);
        }

        var errors = validationResult.Errors
            .GroupBy(e => e.PropertyName)
            .ToDictionary(
                g => g.Key,
                g => g.Select(e => e.ErrorMessage).Distinct().ToArray());

        return Results.ValidationProblem(
            errors,
            title: "One or more validation errors occurred.",
            type: "https://httpstatuses.io/400",
            extensions: new Dictionary<string, object?>
            {
                ["traceId"] = context.HttpContext.TraceIdentifier
            });
    }
}

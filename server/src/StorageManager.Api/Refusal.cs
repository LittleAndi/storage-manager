using Microsoft.AspNetCore.Diagnostics;

namespace StorageManager.Api;

/// <summary>
/// Stops a request with an answer to the caller. Thrown inside a transaction it also undoes
/// what the request had changed so far.
/// </summary>
public class Refusal(int status, string message) : Exception(message)
{
    public int Status { get; } = status;

    public static Refusal NotFound() => new(StatusCodes.Status404NotFound, "Not found");
    public static Refusal Forbidden() => new(StatusCodes.Status403Forbidden, "Your role doesn't allow this");
    public static Refusal Invalid(string message) => new(StatusCodes.Status400BadRequest, message);
}

public class RefusalHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken stop)
    {
        if (exception is not Refusal refusal) return false;
        await Results.Problem(refusal.Message, statusCode: refusal.Status).ExecuteAsync(context);
        return true;
    }
}

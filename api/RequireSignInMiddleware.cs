using Microsoft.AspNetCore.Http;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Middleware;

/// <summary>
/// Requires a signed-in Storage Manager user for every HTTP function. It runs before the
/// function, so a new endpoint is covered without doing anything.
/// </summary>
public class RequireSignInMiddleware(SupabaseTokenValidator validator) : IFunctionsWorkerMiddleware
{
    // Not "Authorization": Azure Static Web Apps replaces that header with its own token
    // before the request reaches a managed function.
    public const string TokenHeader = "X-Access-Token";

    public async Task Invoke(FunctionContext context, FunctionExecutionDelegate next)
    {
        var http = context.GetHttpContext();
        if (http is null)
        {
            // Never let an HTTP request through unchecked
            if (context.FunctionDefinition.InputBindings.Values.Any(b => b.Type == "httpTrigger"))
            {
                throw new InvalidOperationException("No HttpContext for an HTTP function");
            }
            // Not an HTTP request, for example a timer
            await next(context);
            return;
        }

        string token = http.Request.Headers[TokenHeader].ToString();
        var check = string.IsNullOrWhiteSpace(token)
            ? TokenCheck.Invalid
            : await validator.CheckAsync(token, http.RequestAborted);

        switch (check)
        {
            case TokenCheck.Valid:
                await next(context);
                return;
            case TokenCheck.Invalid:
                await Reject(http, StatusCodes.Status401Unauthorized, "sign-in required");
                return;
            case TokenCheck.Unavailable:
                await Reject(http, StatusCodes.Status503ServiceUnavailable, "could not check sign-in, try again");
                return;
            default:
                await Reject(http, StatusCodes.Status500InternalServerError, "server misconfiguration");
                return;
        }
    }

    private static Task Reject(HttpContext http, int status, string error)
    {
        http.Response.StatusCode = status;
        return http.Response.WriteAsJsonAsync(new { error });
    }
}

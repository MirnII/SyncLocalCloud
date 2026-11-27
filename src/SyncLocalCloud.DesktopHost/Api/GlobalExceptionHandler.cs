using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using SyncLocalCloud.Domain.Common;

namespace SyncLocalCloud.DesktopHost.Api;

public sealed class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (exception is DomainException domainEx)
        {
            var statusCode = domainEx.Code switch
            {
                "AUTH_INVALID_CREDENTIALS" or "AUTH_INVALID_DEVICE_TOKEN" or "DEVICE_REVOKED" => StatusCodes.Status401Unauthorized,
                "AUTH_USER_DEACTIVATED" or "PATH_TRAVERSAL_DETECTED" => StatusCodes.Status403Forbidden,
                "FILE_NOT_FOUND" or "FILE_MISSING_ON_DISK" or "USER_NOT_FOUND" => StatusCodes.Status404NotFound,
                "AUTH_USERNAME_TAKEN" => StatusCodes.Status409Conflict,
                "SUBSPACE_QUOTA_EXCEEDED" => StatusCodes.Status507InsufficientStorage,
                _ => StatusCodes.Status400BadRequest
            };

            httpContext.Response.StatusCode = statusCode;
            await httpContext.Response.WriteAsJsonAsync(new ProblemDetails
            {
                Status = statusCode,
                Title = domainEx.Code,
                Detail = domainEx.Message
            }, cancellationToken);

            return true;
        }

        logger.LogError(exception, "Необработанная ошибка сервера при запросе {Method} {Path}",
            httpContext.Request.Method, httpContext.Request.Path);

        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await httpContext.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = StatusCodes.Status500InternalServerError,
            Title = "INTERNAL_SERVER_ERROR",
            Detail = $"Внутренняя ошибка сервера: {exception.GetType().Name} — {exception.Message}"
        }, cancellationToken);

        return true;
    }
}

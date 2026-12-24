using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace DoctorSlot.Common;

/// <summary>Turns exceptions into RFC 9457 problem responses, without leaking internals on unexpected errors.</summary>
public class ApiExceptionHandler(IProblemDetailsService problems, ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    private const int SqliteConstraintError = 19;

    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        var (status, title, detail) = exception switch
        {
            NotFoundException e => (404, "Not found", e.Message),
            BusinessRuleException e => (400, "Request not allowed", e.Message),
            ConflictException e => (409, "Conflict", e.Message),
            BadHttpRequestException e => (e.StatusCode, "Bad request", "The request could not be read."),
            // Two requests passed the same check at once and the database constraint caught the second.
            DbUpdateException { InnerException: SqliteException { SqliteErrorCode: SqliteConstraintError } } =>
                (409, "Conflict", "The change conflicts with existing data. Reload and try again."),
            _ => (500, "Unexpected error", "Something went wrong on the server.")
        };

        if (status >= 500)
            logger.LogError(exception, "Unhandled exception for {Method} {Path}",
                context.Request.Method, context.Request.Path);

        context.Response.StatusCode = status;
        return await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails { Status = status, Title = title, Detail = detail }
        });
    }
}

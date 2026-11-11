using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Api.Middleware;

public sealed class AssistantSchemaReadinessMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, IAssistantSchemaReadiness readiness)
    {
        if (context.Request.Path.StartsWithSegments("/api/assistant"))
        {
            var state = await readiness.CheckAsync(context.RequestAborted);
            if (state != AssistantSchemaState.Ready)
            {
                context.Response.Headers.RetryAfter = "60";
                throw new AppException(state == AssistantSchemaState.MigrationRequired
                    ? ErrorCode.ASSISTANT_SCHEMA_NOT_READY : ErrorCode.ASSISTANT_STORAGE_UNAVAILABLE);
            }
        }
        await next(context);
    }
}

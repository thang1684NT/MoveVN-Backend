using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Models;
using Microsoft.AspNetCore.Http;
using System.Net;
using System.Text.Json;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Api.Middleware;

public class GlobalExceptionMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<GlobalExceptionMiddleware> _logger;

    public GlobalExceptionMiddleware(RequestDelegate next, ILogger<GlobalExceptionMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var safePath = System.Text.RegularExpressions.Regex.Replace(context.Request.Path.Value ?? "",
            @"(?i)(/api/assistant/actions/)[^/]+", "$1[redacted]", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromMilliseconds(50));
        try
        {
            await _next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // A disconnected client can cancel an in-flight Redis/database call.
            // The request can no longer receive an error response, so do not report it as a server failure.
            _logger.LogDebug("Request {Path} was cancelled by the client.", safePath);
        }
        catch (Exception exception)
        {
            if (exception is PayoutOutcomeUnknownException)
            {
                // A payout may already have reached the bank; keep this high severity despite its 409 response.
                _logger.LogCritical(exception, "Payout outcome requires reconciliation for request {Path}.", safePath);
            }
            else if (IsClientError(exception))
            {
                _logger.LogInformation("Request {Path} was rejected with {Code}: {Message}",
                    safePath, GetErrorCode(exception), exception.Message);
            }
            else
            {
                _logger.LogError(exception, "Unhandled exception occurred while processing request {Path}.", safePath);
            }

            await HandleExceptionAsync(context, exception);
        }
    }

    private static bool IsClientError(Exception exception) => exception switch
    {
        AssistantProviderException => true,
        AppException appException => (int)appException.ErrorCode.HttpCode is >= 400 and < 500,
        ValidationException or NotFoundException => true,
        _ => false
    };

    private static string GetErrorCode(Exception exception) => exception switch
    {
        AssistantProviderException assistant => assistant.Code,
        AppException appException => appException.ErrorCode.Code,
        ValidationException => "400",
        NotFoundException => "404",
        _ => "unknown"
    };

    private static Task HandleExceptionAsync(HttpContext context, Exception exception)
    {
        var traceId = System.Diagnostics.Activity.Current?.Id ?? context.TraceIdentifier;
        var response = exception switch
        {
            AssistantProviderException assistant => new ApiResponse<object> {
                Status = false, Code = assistant.Code,
                Message = assistant.Code is "AI_STATE_SYNC_PENDING" or "AI_STALE_CONTEXT" or "AI_STALE_ATTEMPT"
                    ? "Hội thoại đang được cập nhật. Bạn vui lòng thử lại sau một chút."
                    : "Chưa thể xử lý yêu cầu lúc này. Bạn thử lại hoặc liên hệ nhân viên nhé.", TraceId = traceId },
            AppException appException => new ApiResponse<object>
            {
                Status = false,
                Code = appException.ErrorCode.Code,
                Message = appException.ErrorCode.Message,
                Errors = appException.Errors?.ToList(),
                Data = appException.Data,
                TraceId = traceId,
            },
            ValidationException validationException => new ApiResponse<object>
            {
                Status = false,
                Code = "400",
                Message = validationException.Errors.FirstOrDefault() ?? validationException.Message,
                Errors = validationException.Errors,
                TraceId = traceId,
            },
            NotFoundException => new ApiResponse<object>
            {
                Status = false,
                Code = "404",
                Message = exception.Message,
                TraceId = traceId,
            },
            PayoutOutcomeUnknownException payoutOutcomeUnknown => new ApiResponse<object>
            {
                Status = false,
                Code = "PAYOUT_REF_UNPERSISTED",
                Message = $"Payout {payoutOutcomeUnknown.PayoutId} có thể đã được tạo nhưng hệ thống chưa lưu được mã giao dịch. Yêu cầu #{payoutOutcomeUnknown.WithdrawalId} đã bị khóa để xác minh thủ công.",
                TraceId = traceId,
            },
            _ => new ApiResponse<object>
            {
                Status = false,
                Code = "500",
                Message = "An unexpected error occurred.",
                TraceId = traceId,
            }
        };

        context.Response.ContentType = "application/json";
        context.Response.StatusCode = exception switch
        {
            AssistantProviderException assistant => assistant.Code is "AI_STALE_CONTEXT" or "AI_STALE_ATTEMPT" ? 409 : 503,
            AppException appException => (int)appException.ErrorCode.HttpCode,
            ValidationException => (int)HttpStatusCode.BadRequest,
            NotFoundException => (int)HttpStatusCode.NotFound,
            PayoutOutcomeUnknownException => (int)HttpStatusCode.Conflict,
            _ => (int)HttpStatusCode.InternalServerError
        };
        if (context.Response.StatusCode == 429 || exception is AssistantProviderException { Code: "AI_STATE_SYNC_PENDING" })
            context.Response.Headers.RetryAfter = "3";

        var json = JsonSerializer.Serialize(response, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });
        return context.Response.WriteAsync(json);
    }
}

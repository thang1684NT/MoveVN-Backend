using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Models;
using Microsoft.AspNetCore.Http;
using System.Net;
using System.Text.Json;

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
        try
        {
            await _next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // A disconnected client can cancel an in-flight Redis/database call.
            // The request can no longer receive an error response, so do not report it as a server failure.
            _logger.LogDebug("Request {Path} was cancelled by the client.", context.Request.Path);
        }
        catch (Exception exception)
        {
            if (exception is PayoutOutcomeUnknownException)
            {
                // A payout may already have reached the bank; keep this high severity despite its 409 response.
                _logger.LogCritical(exception, "Payout outcome requires reconciliation for request {Path}.", context.Request.Path);
            }
            else if (IsClientError(exception))
            {
                _logger.LogInformation("Request {Path} was rejected with {Code}: {Message}",
                    context.Request.Path, GetErrorCode(exception), exception.Message);
            }
            else
            {
                _logger.LogError(exception, "Unhandled exception occurred while processing request {Path}.", context.Request.Path);
            }

            await HandleExceptionAsync(context, exception);
        }
    }

    private static bool IsClientError(Exception exception) => exception switch
    {
        AppException appException => (int)appException.ErrorCode.HttpCode is >= 400 and < 500,
        ValidationException or NotFoundException => true,
        _ => false
    };

    private static string GetErrorCode(Exception exception) => exception switch
    {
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
            AppException appException => (int)appException.ErrorCode.HttpCode,
            ValidationException => (int)HttpStatusCode.BadRequest,
            NotFoundException => (int)HttpStatusCode.NotFound,
            PayoutOutcomeUnknownException => (int)HttpStatusCode.Conflict,
            _ => (int)HttpStatusCode.InternalServerError
        };

        var json = JsonSerializer.Serialize(response, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });
        return context.Response.WriteAsync(json);
    }
}

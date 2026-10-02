using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using MoveVN.Application.Common.Models;

namespace MoveVN.Api.Filters;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class InternalApiKeyAttribute : Attribute, IAsyncAuthorizationFilter
{
    public const string HeaderName = "X-API-Key";

    public Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var configuration = context.HttpContext.RequestServices.GetRequiredService<IConfiguration>();
        var expectedKey = configuration["AI_SEARCH_API_KEY"] ?? configuration["AI_VERIFICATION_API_KEY"];
        var providedKey = context.HttpContext.Request.Headers[HeaderName].ToString();

        if (string.IsNullOrWhiteSpace(expectedKey) || providedKey != expectedKey)
        {
            context.Result = new UnauthorizedObjectResult(ApiResponse<object>.Failed("401", "Invalid internal API key."));
        }

        return Task.CompletedTask;
    }
}

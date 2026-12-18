using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;

namespace MoveVN.Api.Extensions;

public static class RateLimitPolicies
{
    public static void AddAuthPolicies(this RateLimiterOptions options)
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

        options.OnRejected = async (context, cancellationToken) =>
        {
            context.HttpContext.Response.ContentType = "application/json";
            var response = new
            {
                Status = false,
                Code = "429",
                Message = "Bạn đã gửi quá nhiều yêu cầu. Vui lòng thử lại sau.",
                Data = (object?)null,
                Errors = (List<string>?)null
            };
            var json = JsonSerializer.Serialize(response, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });
            await context.HttpContext.Response.WriteAsync(json, cancellationToken);
        };

        options.AddPolicy("AuthLogin", Partition("AuthLogin", 30, TimeSpan.FromMinutes(1)));
        options.AddPolicy("AuthRegister", Partition("AuthRegister", 3, TimeSpan.FromMinutes(5)));
        options.AddPolicy("AuthForgotPassword", Partition("AuthForgotPassword", 3, TimeSpan.FromMinutes(5)));
        options.AddPolicy("AuthResetPassword", Partition("AuthResetPassword", 3, TimeSpan.FromMinutes(5)));
        options.AddPolicy("AuthVerifyOtp", Partition("AuthVerifyOtp", 5, TimeSpan.FromMinutes(2)));
        options.AddPolicy("AuthResendOtp", Partition("AuthResendOtp", 3, TimeSpan.FromMinutes(5)));
        options.AddPolicy("AuthChangePassword", Partition("AuthChangePassword", 5, TimeSpan.FromMinutes(1)));
        options.AddPolicy("AuthRefresh", Partition("AuthRefresh", 120, TimeSpan.FromMinutes(1)));
    }

    public static void AddMiscPolicies(this RateLimiterOptions options)
    {
        options.AddPolicy("NationalIdUpload", Partition("NationalIdUpload", 5, TimeSpan.FromMinutes(1)));
        options.AddPolicy("PublicVehicleSearch", Partition("PublicVehicleSearch", 120, TimeSpan.FromMinutes(1)));

        // Tra cứu thanh toán theo orderCode: giới hạn theo từng user (rơi về IP nếu chưa
        // đăng nhập) để chặn dò mã đơn hàng loạt. Luồng polling hợp lệ chỉ cần
        // tối đa ~10 attempt/3s cho mỗi lượt thanh toán nên 20/phút là dư dả.
        options.AddPolicy("PaymentCheck", Partition("PaymentCheck", 20, TimeSpan.FromMinutes(1)));
    }

    /// <summary>
    /// Hợp đồng: OTP/PIN đã có khoá theo bản ghi (5 lần sai) nên lớp này chỉ chặn
    /// spam ở tầng HTTP — gửi OTP hàng loạt, thử PIN trên nhiều hợp đồng, xuất PDF
    /// liên tục. Mọi endpoint hợp đồng đều [Authorize] nên khoá theo user.
    /// </summary>
    public static void AddContractPolicies(this RateLimiterOptions options)
    {
        options.AddPolicy("ContractOtpSend", UserPartition("ContractOtpSend", 5, TimeSpan.FromMinutes(10)));
        options.AddPolicy("ContractOtpVerify", UserPartition("ContractOtpVerify", 10, TimeSpan.FromMinutes(5)));
        options.AddPolicy("ContractPin", UserPartition("ContractPin", 5, TimeSpan.FromMinutes(5)));
        options.AddPolicy("ContractWrite", UserPartition("ContractWrite", 20, TimeSpan.FromMinutes(1)));
        options.AddPolicy("ContractPdf", UserPartition("ContractPdf", 10, TimeSpan.FromMinutes(5)));
    }

    private static Func<HttpContext, RateLimitPartition<string>> UserPartition(
        string policyName,
        int permitLimit,
        TimeSpan window)
    {
        return context => RateLimitPartition.GetFixedWindowLimiter(
            $"{policyName}:{UserKey(context)}",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permitLimit,
                Window = window,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0
            });
    }

    private static string UserKey(HttpContext context)
    {
        var userId = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return string.IsNullOrWhiteSpace(userId) ? ClientKey(context) : "u:" + userId;
    }

    private static Func<HttpContext, RateLimitPartition<string>> Partition(
        string policyName,
        int permitLimit,
        TimeSpan window)
    {
        return context => RateLimitPartition.GetFixedWindowLimiter(
            $"{policyName}:{ClientKey(context)}",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permitLimit,
                Window = window,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0
            });
    }

    private static string ClientKey(HttpContext context)
    {
        var userId = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!string.IsNullOrWhiteSpace(userId))
        {
            return "u:" + userId;
        }

        var remoteIp = context.Connection.RemoteIpAddress;
        var forwardedFor = context.Request.Headers["X-Forwarded-For"].ToString();
        // Chỉ tin X-Forwarded-For khi request đến từ proxy nội bộ (Render/Cloudflare...).
        // Lấy entry cuối vì đó là IP do proxy gần nhất ghi nhận, tránh giả mạo entry đầu.
        if (!string.IsNullOrWhiteSpace(forwardedFor) && (remoteIp is null || IsPrivateNetwork(remoteIp)))
        {
            var last = forwardedFor
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .LastOrDefault();
            if (TryParseForwardedIp(last, out var forwardedIp))
            {
                return "ip:" + forwardedIp;
            }
        }

        return "ip:" + (remoteIp?.ToString() ?? "unknown");
    }

    private static bool TryParseForwardedIp(string? raw, out IPAddress? ipAddress)
    {
        ipAddress = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        if (IPAddress.TryParse(raw, out ipAddress))
        {
            return true;
        }

        // Azure App Service gửi X-Forwarded-For kèm cổng (vd: 14.161.x.x:54321 hoặc [::1]:54321).
        if (IPEndPoint.TryParse(raw, out var endPoint))
        {
            ipAddress = endPoint.Address;
            return true;
        }

        return false;
    }

    private static bool IsPrivateNetwork(IPAddress address)
    {
        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        var bytes = address.GetAddressBytes();
        return address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
            && (bytes[0] == 10
                || bytes[0] == 127
                || bytes[0] == 192 && bytes[1] == 168
                || bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31);
    }
}

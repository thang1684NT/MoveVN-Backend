using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MoveVN.Application.Interfaces;
using PayOS;
using PayOS.Models.V1.Payouts;
using PayOS.Models.V1.PayoutsAccount;
using PayOS.Models.V2.PaymentRequests;
using PayOS.Models.Webhooks;

namespace MoveVN.Infrastructure.Services;

public class PayOsService : IPayOsService
{
    private readonly PayOSClient _payOS;
    private readonly PayOSClient _payOSPayout;
    private readonly PayOsSettings _settings;
    private readonly ILogger<PayOsService> _logger;

    public PayOsService(IOptions<PayOsSettings> settings, ILogger<PayOsService> logger)
    {
        _settings = settings.Value;
        _logger = logger;
        // KHÔNG throw ở ctor: PayOsService được inject rộng (booking/ví/hợp đồng/job),
        // thiếu key chỉ được chặn đúng thao tác PayOS (degraded mode), còn lại chạy bình thường.
        // Key lấy từ biến môi trường / .env (PAYOS__ClientId/ApiKey/ChecksumKey), KHÔNG để trong appsettings.
        if (string.IsNullOrWhiteSpace(_settings.ClientId)
            || string.IsNullOrWhiteSpace(_settings.ApiKey)
            || string.IsNullOrWhiteSpace(_settings.ChecksumKey))
        {
            _logger.LogWarning("PayOS chưa được cấu hình (thiếu ClientId/ApiKey/ChecksumKey). Các thao tác PayOS sẽ báo lỗi rõ ràng, các chức năng khác vẫn chạy.");
        }

        _payOS = new PayOSClient(_settings.ClientId, _settings.ApiKey, _settings.ChecksumKey);
        _payOSPayout = new PayOSClient(_settings.PayoutClientId, _settings.PayoutApiKey, _settings.PayoutChecksumKey);
    }

    private void EnsureConfigured(string operation)
    {
        if (string.IsNullOrWhiteSpace(_settings.ClientId)
            || string.IsNullOrWhiteSpace(_settings.ApiKey)
            || string.IsNullOrWhiteSpace(_settings.ChecksumKey))
        {
            throw new InvalidOperationException(
                $"Không thể {operation} vì thiếu cấu hình PayOS (ClientId/ApiKey/ChecksumKey). " +
                "Bổ sung PAYOS__ClientId, PAYOS__ApiKey, PAYOS__ChecksumKey vào file .env rồi khởi động lại API.");
        }
    }

    private void EnsurePayoutConfigured()
    {
        if (!_settings.PayoutEnabled)
            throw new InvalidOperationException("Thiếu cấu hình PayOS chi hộ (PayoutClientId/PayoutApiKey/PayoutChecksumKey).");
    }

    public bool IsPayoutConfigured => _settings.PayoutEnabled;

    public async Task<PaymentLinkResult> CreatePaymentLinkAsync(CreatePaymentLinkInput input)
    {
        EnsureConfigured("tạo link thanh toán");
        var items = input.Items?.Select(i => new PaymentLinkItem { Name = i.Name, Quantity = i.Quantity, Price = i.Price }).ToList()
                    ?? new List<PaymentLinkItem> { new PaymentLinkItem { Name = "Thanh toan dat xe", Quantity = 1, Price = input.Amount } };

        var expiredAt = input.ExpireAfterMinutes.HasValue
            ? (int)DateTimeOffset.UtcNow.AddMinutes(input.ExpireAfterMinutes.Value).ToUnixTimeSeconds()
            : 0;

        var paymentData = new CreatePaymentLinkRequest
        {
            OrderCode = input.OrderCode,
            Amount = input.Amount,
            Description = TruncateDescription(input.Description),
            Items = items,
            CancelUrl = input.CancelUrl ?? _settings.CancelUrl,
            ReturnUrl = input.ReturnUrl ?? _settings.ReturnUrl,
            ExpiredAt = expiredAt > 0 ? expiredAt : null
        };

        _logger.LogInformation("Creating PayOS payment link: OrderCode={OrderCode}, Amount={Amount}",
            input.OrderCode, input.Amount);

        var response = await _payOS.PaymentRequests.CreateAsync(paymentData);

        return new PaymentLinkResult
        {
            CheckoutUrl = response.CheckoutUrl,
            QrCode = response.QrCode,
            PaymentLinkId = response.PaymentLinkId,
            OrderCode = response.OrderCode,
            Bin = response.Bin,
            AccountNumber = response.AccountNumber,
            AccountName = response.AccountName,
            ExpiredAt = response.ExpiredAt > 0 ? response.ExpiredAt : null
        };
    }

    public async Task<PaymentLinkInfo> GetPaymentLinkInfoAsync(long orderCode)
    {
        EnsureConfigured("tra cứu trạng thái thanh toán");
        var response = await _payOS.PaymentRequests.GetAsync(orderCode);

        return new PaymentLinkInfo
        {
            OrderCode = response.OrderCode,
            Amount = (int)response.Amount,
            AmountPaid = (int)response.AmountPaid,
            Status = response.Status.ToString()
        };
    }

    public async Task CancelPaymentLinkAsync(long orderCode, string reason)
    {
        EnsureConfigured("hủy link thanh toán");
        _logger.LogInformation("Cancelling PayOS payment link: OrderCode={OrderCode}, Reason={Reason}",
            orderCode, reason);

        await _payOS.PaymentRequests.CancelAsync(orderCode, reason);
    }

    public async Task<PayoutResult> CreatePayoutAsync(CreatePayoutInput input)
    {
        EnsurePayoutConfigured();
        _logger.LogInformation("Creating PayOS payout: Ref={ReferenceId}, Amount={Amount}, Bank={BankBin}/{Account}",
            input.ReferenceId, input.Amount, input.ToBin, input.ToAccountNumber);

        var payoutRequest = new PayoutRequest
        {
            ReferenceId = input.ReferenceId,
            Amount = input.Amount,
            Description = TruncateDescription(input.Description),
            ToBin = input.ToBin,
            ToAccountNumber = input.ToAccountNumber
        };

        _logger.LogInformation("PayOS payout request: ReferenceId={ReferenceId}, Amount={Amount}, ToBin={ToBin}, ToAccount={ToAccount}, Desc={Desc}",
            payoutRequest.ReferenceId, payoutRequest.Amount, payoutRequest.ToBin, payoutRequest.ToAccountNumber, payoutRequest.Description);

        try
        {
            var response = await _payOSPayout.Payouts.CreateAsync(payoutRequest, input.ReferenceId);

            _logger.LogInformation("PayOS payout success: PayoutId={PayoutId}, State={State}",
                response.Id, response.ApprovalState);

            return new PayoutResult
            {
                PayoutId = response.Id,
                ReferenceId = response.ReferenceId,
                State = response.ApprovalState.ToString()
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "PayOS payout FAILED: Ref={ReferenceId}, StatusCode={StatusCode}, ErrorCode={ErrorCode}, Message={Message}",
                input.ReferenceId,
                ex.GetType().Name,
                ex.Data.Contains("ErrorCode") ? ex.Data["ErrorCode"] : "N/A",
                ex.Message);
            throw;
        }
    }

    public async Task<PayoutInfo> GetPayoutInfoAsync(string payoutId)
    {
        EnsureConfigured("tra cứu lệnh chi hộ");
        var response = await _payOSPayout.Payouts.GetAsync(payoutId);

        var transaction = response.Transactions?.SingleOrDefault();
        return new PayoutInfo
        {
            PayoutId = response.Id,
            ReferenceId = response.ReferenceId,
            ToBin = transaction?.ToBin ?? "",
            ToAccountNumber = transaction?.ToAccountNumber ?? "",
            State = transaction?.State.ToString() ?? "UNKNOWN",
            Amount = response.Transactions != null && response.Transactions.Count > 0 
                ? (int)response.Transactions[0].Amount 
                : 0
        };
    }

    public async Task<PayoutInfo?> FindPayoutByReferenceAsync(string referenceId)
    {
        EnsurePayoutConfigured();
        var result = await _payOSPayout.Payouts.ListAsync(new GetPayoutListParam { ReferenceId = referenceId, Limit = 2 });
        var payout = result.Data.SingleOrDefault();
        return payout is null ? null : await GetPayoutInfoAsync(payout.Id);
    }

    public async Task<decimal> GetPayoutBalanceAsync()
    {
        EnsurePayoutConfigured();
        try
        {
            _logger.LogInformation("Calling PayOS payout balance API...");
            var response = await _payOSPayout.PayoutsAccount.GetBalanceAsync();
            _logger.LogInformation("PayOS payout balance response: Balance={Balance}, AccountNumber={Account}, AccountName={AccountName}",
                response.Balance, response.AccountNumber, response.AccountName);
            if (decimal.TryParse(response.Balance, out var balance))
            {
                return balance;
            }
            return 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "PayOS payout balance FAILED: {Message}", ex.Message);
            throw;
        }
    }

    public async Task<bool> VerifyWebhookSignatureAsync(string rawBody)
    {
        if (string.IsNullOrWhiteSpace(_settings.ChecksumKey))
        {
            _logger.LogWarning("PayOS webhook signature cannot be verified: missing ChecksumKey. Rejecting webhook.");
            return false;
        }

        try
        {
            var webhook = JsonSerializer.Deserialize<Webhook>(rawBody);
            if (webhook == null) return false;

            // VerifyAsync requires the full Webhook object (chữ ký nằm trong chính payload).
            var verifiedData = await _payOS.Webhooks.VerifyAsync(webhook);
            return verifiedData != null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "PayOS webhook signature verification failed");
            return false;
        }
    }

    /// <summary>
    /// PayOS description is limited to 25 characters.
    /// </summary>
    private static string TruncateDescription(string description)
    {
        if (string.IsNullOrWhiteSpace(description))
            return "MOVEVN";

        var clean = description
            .Replace(" ", "")
            .ToUpperInvariant();

        return clean.Length <= 25 ? clean : clean[..25];
    }
}

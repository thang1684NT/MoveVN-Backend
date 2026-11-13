using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Common;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.EmailAccounts.DTOs;
using MoveVN.Application.Modules.EmailAccounts.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services;

public sealed class EmailAccountService : IEmailAccountService
{
    private static readonly string[] AutomaticEmailTypes = ["Otp", "DepositRequest", "Notification", "BookingReminder"];

    private readonly AppDbContext _context;
    private readonly IEncryptionService _encryption;
    private readonly SmtpEmailSender _smtpSender;
    private readonly ILogger<EmailAccountService> _logger;

    public EmailAccountService(
        AppDbContext context,
        IEncryptionService encryption,
        SmtpEmailSender smtpSender,
        ILogger<EmailAccountService> logger)
    {
        _context = context;
        _encryption = encryption;
        _smtpSender = smtpSender;
        _logger = logger;
    }

    public async Task<PagedResult<EmailAccountResponse>> GetAllAsync(
        string? keyword,
        bool? isActive,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var query = _context.EmailAccounts.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var normalized = keyword.Trim().ToLowerInvariant();
            query = query.Where(account =>
                account.Code.ToLower().Contains(normalized)
                || account.DisplayName.ToLower().Contains(normalized)
                || account.FromEmail.ToLower().Contains(normalized));
        }

        if (isActive.HasValue)
        {
            query = query.Where(account => account.IsActive == isActive.Value);
        }

        var safePage = Math.Max(page, 1);
        var safePageSize = Math.Clamp(pageSize, 1, 100);
        var totalCount = await query.CountAsync(cancellationToken);
        var accounts = await query
            .OrderByDescending(account => account.IsActive)
            .ThenBy(account => account.Id)
            .Skip((safePage - 1) * safePageSize)
            .Take(safePageSize)
            .ToListAsync(cancellationToken);

        var routing = await _context.EmailRoutingRules
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return new PagedResult<EmailAccountResponse>
        {
            Items = accounts.Select(account => ToResponse(account, now, routing)).ToList(),
            TotalCount = totalCount,
            Page = safePage,
            PageSize = safePageSize
        };
    }

    public async Task<List<EmailAccountOptionResponse>> GetOptionsAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var accounts = await _context.EmailAccounts
            .AsNoTracking()
            .Where(account => account.IsActive)
            .OrderBy(account => account.DisplayName)
            .ToListAsync(cancellationToken);

        return accounts
            .Select(account => new EmailAccountOptionResponse
            {
                Id = account.Id,
                Code = account.Code,
                DisplayName = account.DisplayName,
                FromEmail = account.FromEmail,
                FromName = account.FromName,
                DailyQuota = account.DailyQuota,
                RemainingQuota = EmailAccountQuota.Remaining(account, now)
            })
            .ToList();
    }

    public async Task<EmailAccountResponse> GetByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        var account = await _context.EmailAccounts
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken)
            ?? throw new AppException(ErrorCode.EMAIL_ACCOUNT_NOT_FOUND);

        var routing = await _context.EmailRoutingRules
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return ToResponse(account, DateTime.UtcNow, routing);
    }

    public async Task<EmailAccountResponse> CreateAsync(CreateEmailAccountRequest request, CancellationToken cancellationToken = default)
    {
        var code = NormalizeCode(request.Code);
        if (await _context.EmailAccounts.AnyAsync(account => account.Code == code, cancellationToken))
        {
            throw new AppException(ErrorCode.EMAIL_ACCOUNT_DUPLICATED);
        }

        var now = DateTime.UtcNow;
        var account = new EmailAccount
        {
            Code = code,
            DisplayName = request.DisplayName.Trim(),
            FromEmail = request.FromEmail.Trim(),
            FromName = request.FromName.Trim(),
            ReplyToEmail = NormalizeOptional(request.ReplyToEmail),
            SmtpHost = request.SmtpHost.Trim(),
            SmtpPort = request.SmtpPort <= 0 ? 587 : request.SmtpPort,
            EnableSsl = request.EnableSsl,
            SmtpUsername = NormalizeOptional(request.SmtpUsername),
            SmtpPasswordEncrypted = string.IsNullOrEmpty(request.SmtpPassword)
                ? null
                : _encryption.Encrypt(request.SmtpPassword),
            DailyQuota = Math.Max(request.DailyQuota, 0),
            SentToday = 0,
            QuotaResetAt = EmailAccountQuota.NextResetAt(now),
            IsActive = request.IsActive,
            CreatedAt = now,
            UpdatedAt = now
        };

        _context.EmailAccounts.Add(account);
        await _context.SaveChangesAsync(cancellationToken);
        return await GetByIdAsync(account.Id, cancellationToken);
    }

    public async Task<EmailAccountResponse> UpdateAsync(long id, UpdateEmailAccountRequest request, CancellationToken cancellationToken = default)
    {
        var account = await _context.EmailAccounts.FirstOrDefaultAsync(item => item.Id == id, cancellationToken)
            ?? throw new AppException(ErrorCode.EMAIL_ACCOUNT_NOT_FOUND);

        var code = NormalizeCode(request.Code);
        if (await _context.EmailAccounts.AnyAsync(item => item.Id != id && item.Code == code, cancellationToken))
        {
            throw new AppException(ErrorCode.EMAIL_ACCOUNT_DUPLICATED);
        }

        account.Code = code;
        account.DisplayName = request.DisplayName.Trim();
        account.FromEmail = request.FromEmail.Trim();
        account.FromName = request.FromName.Trim();
        account.ReplyToEmail = NormalizeOptional(request.ReplyToEmail);
        account.SmtpHost = request.SmtpHost.Trim();
        account.SmtpPort = request.SmtpPort <= 0 ? 587 : request.SmtpPort;
        account.EnableSsl = request.EnableSsl;
        account.SmtpUsername = NormalizeOptional(request.SmtpUsername);
        if (!string.IsNullOrEmpty(request.SmtpPassword))
        {
            account.SmtpPasswordEncrypted = _encryption.Encrypt(request.SmtpPassword);
        }

        account.DailyQuota = Math.Max(request.DailyQuota, 0);
        account.IsActive = request.IsActive;
        account.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        return await GetByIdAsync(account.Id, cancellationToken);
    }

    public async Task DeleteAsync(long id, CancellationToken cancellationToken = default)
    {
        var account = await _context.EmailAccounts.FirstOrDefaultAsync(item => item.Id == id, cancellationToken)
            ?? throw new AppException(ErrorCode.EMAIL_ACCOUNT_NOT_FOUND);

        var referencedByLogs = await _context.EmailLogs.AnyAsync(log => log.EmailAccountId == id, cancellationToken);
        var referencedByRouting = await _context.EmailRoutingRules.AnyAsync(
            rule => rule.PrimaryEmailAccountId == id || rule.FallbackEmailAccountId == id,
            cancellationToken);

        if (referencedByLogs || referencedByRouting)
        {
            throw new AppException(ErrorCode.EMAIL_ACCOUNT_IN_USE);
        }

        _context.EmailAccounts.Remove(account);
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task<EmailAccountResponse> SetStatusAsync(long id, bool isActive, CancellationToken cancellationToken = default)
    {
        var account = await _context.EmailAccounts.FirstOrDefaultAsync(item => item.Id == id, cancellationToken)
            ?? throw new AppException(ErrorCode.EMAIL_ACCOUNT_NOT_FOUND);

        account.IsActive = isActive;
        account.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        return await GetByIdAsync(account.Id, cancellationToken);
    }

    public async Task TestAsync(long id, string toEmail, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(toEmail))
        {
            throw new AppException(ErrorCode.VALIDATION_ERROR, ["Vui lòng nhập email nhận thử."]);
        }

        var account = await _context.EmailAccounts.FirstOrDefaultAsync(item => item.Id == id, cancellationToken)
            ?? throw new AppException(ErrorCode.EMAIL_ACCOUNT_NOT_FOUND);

        try
        {
            await _smtpSender.SendTestAsync(account, toEmail.Trim(), cancellationToken);
            account.LastTestedAt = DateTime.UtcNow;
            account.LastTestResult = $"OK - {toEmail.Trim()}";
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            account.LastTestedAt = DateTime.UtcNow;
            account.LastTestResult = Truncate($"Lỗi - {exception.Message}", 500);
            await _context.SaveChangesAsync(CancellationToken.None);
            _logger.LogWarning(exception, "Email account {EmailAccountId} test failed.", id);
            throw new AppException(ErrorCode.EMAIL_ACCOUNT_TEST_FAILED);
        }

        account.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task<List<EmailRoutingRuleResponse>> GetRoutingAsync(CancellationToken cancellationToken = default)
    {
        var accounts = await _context.EmailAccounts
            .AsNoTracking()
            .ToDictionaryAsync(account => account.Id, cancellationToken);
        var rules = await _context.EmailRoutingRules
            .AsNoTracking()
            .ToDictionaryAsync(rule => rule.EmailType, cancellationToken);

        return AutomaticEmailTypes.Select(emailType =>
        {
            rules.TryGetValue(emailType, out var rule);
            return new EmailRoutingRuleResponse
            {
                EmailType = emailType,
                PrimaryEmailAccountId = rule?.PrimaryEmailAccountId,
                PrimaryEmailAccountName = ResolveAccountName(rule?.PrimaryEmailAccountId, accounts),
                PrimaryFromEmail = ResolveFromEmail(rule?.PrimaryEmailAccountId, accounts),
                FallbackEmailAccountId = rule?.FallbackEmailAccountId,
                FallbackEmailAccountName = ResolveAccountName(rule?.FallbackEmailAccountId, accounts),
                FallbackFromEmail = ResolveFromEmail(rule?.FallbackEmailAccountId, accounts)
            };
        }).ToList();
    }

    public async Task<EmailRoutingRuleResponse> UpdateRoutingAsync(
        string emailType,
        UpdateEmailRoutingRuleRequest request,
        CancellationToken cancellationToken = default)
    {
        var normalizedType = emailType.Trim();
        if (!AutomaticEmailTypes.Contains(normalizedType, StringComparer.OrdinalIgnoreCase))
        {
            throw new AppException(ErrorCode.EMAIL_ROUTING_TYPE_INVALID);
        }

        if (request.PrimaryEmailAccountId is long primaryId
            && !await _context.EmailAccounts.AnyAsync(account => account.Id == primaryId, cancellationToken))
        {
            throw new AppException(ErrorCode.EMAIL_ACCOUNT_NOT_FOUND);
        }

        if (request.FallbackEmailAccountId is long fallbackId
            && !await _context.EmailAccounts.AnyAsync(account => account.Id == fallbackId, cancellationToken))
        {
            throw new AppException(ErrorCode.EMAIL_ACCOUNT_NOT_FOUND);
        }

        var rule = await _context.EmailRoutingRules
            .FirstOrDefaultAsync(item => item.EmailType == normalizedType, cancellationToken);
        if (rule is null)
        {
            rule = new EmailRoutingRule { EmailType = normalizedType };
            _context.EmailRoutingRules.Add(rule);
        }

        rule.PrimaryEmailAccountId = request.PrimaryEmailAccountId;
        rule.FallbackEmailAccountId = request.FallbackEmailAccountId;
        rule.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);

        var routing = await GetRoutingAsync(cancellationToken);
        return routing.First(item => item.EmailType == normalizedType);
    }

    private static EmailAccountResponse ToResponse(
        EmailAccount account,
        DateTime now,
        IReadOnlyCollection<EmailRoutingRule> routing)
    {
        return new EmailAccountResponse
        {
            Id = account.Id,
            Code = account.Code,
            DisplayName = account.DisplayName,
            FromEmail = account.FromEmail,
            FromName = account.FromName,
            ReplyToEmail = account.ReplyToEmail,
            SmtpHost = account.SmtpHost,
            SmtpPort = account.SmtpPort,
            EnableSsl = account.EnableSsl,
            SmtpUsername = account.SmtpUsername,
            HasPassword = !string.IsNullOrWhiteSpace(account.SmtpPasswordEncrypted),
            DailyQuota = account.DailyQuota,
            SentToday = EmailAccountQuota.UsedToday(account, now),
            RemainingQuota = EmailAccountQuota.Remaining(account, now),
            QuotaResetAt = account.QuotaResetAt,
            IsActive = account.IsActive,
            LastTestedAt = account.LastTestedAt,
            LastTestResult = account.LastTestResult,
            CreatedAt = account.CreatedAt,
            UpdatedAt = account.UpdatedAt,
            Purposes = routing
                .Where(rule => rule.PrimaryEmailAccountId == account.Id || rule.FallbackEmailAccountId == account.Id)
                .Select(rule => rule.EmailType)
                .Distinct()
                .ToList()
        };
    }

    private static string? ResolveAccountName(long? id, IReadOnlyDictionary<long, EmailAccount> accounts)
        => id is long accountId && accounts.TryGetValue(accountId, out var account)
            ? $"{account.DisplayName} ({account.Code})"
            : null;

    private static string? ResolveFromEmail(long? id, IReadOnlyDictionary<long, EmailAccount> accounts)
        => id is long accountId && accounts.TryGetValue(accountId, out var account)
            ? account.FromEmail
            : null;

    private static string NormalizeCode(string code)
        => code.Trim().ToUpperInvariant();

    private static string? NormalizeOptional(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Truncate(string value, int maxLength)
        => value.Length <= maxLength ? value : value[..maxLength];
}

using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services;

public sealed class EmailAccountResolver(AppDbContext context) : IEmailAccountResolver
{
    private readonly AppDbContext _context = context;

    public async Task<EmailAccount?> ResolveAsync(string emailType, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var normalizedType = emailType.Trim();
        var rule = await _context.EmailRoutingRules
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.EmailType == normalizedType, cancellationToken);

        if (rule is not null)
        {
            var primary = await LoadAvailableAsync(rule.PrimaryEmailAccountId, now, cancellationToken);
            if (primary is not null)
            {
                return primary;
            }

            var fallback = await LoadAvailableAsync(rule.FallbackEmailAccountId, now, cancellationToken);
            if (fallback is not null)
            {
                return fallback;
            }
        }

        var candidates = await _context.EmailAccounts
            .AsNoTracking()
            .Where(account => account.IsActive)
            .OrderBy(account => account.Id)
            .ToListAsync(cancellationToken);

        return candidates.FirstOrDefault(account => EmailAccountQuota.HasAvailable(account, now));
    }

    public Task<EmailAccount?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
        => _context.EmailAccounts
            .AsNoTracking()
            .FirstOrDefaultAsync(account => account.Id == id, cancellationToken);

    private async Task<EmailAccount?> LoadAvailableAsync(long? accountId, DateTime now, CancellationToken cancellationToken)
    {
        if (accountId is not long id)
        {
            return null;
        }

        var account = await _context.EmailAccounts
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);

        return account is not null && EmailAccountQuota.HasAvailable(account, now) ? account : null;
    }
}

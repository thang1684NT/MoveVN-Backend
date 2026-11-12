using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.EmailAccounts.DTOs;

namespace MoveVN.Application.Modules.EmailAccounts.Interfaces;

public interface IEmailAccountService
{
    Task<PagedResult<EmailAccountResponse>> GetAllAsync(
        string? keyword,
        bool? isActive,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<List<EmailAccountOptionResponse>> GetOptionsAsync(CancellationToken cancellationToken = default);

    Task<EmailAccountResponse> GetByIdAsync(long id, CancellationToken cancellationToken = default);

    Task<EmailAccountResponse> CreateAsync(CreateEmailAccountRequest request, CancellationToken cancellationToken = default);

    Task<EmailAccountResponse> UpdateAsync(long id, UpdateEmailAccountRequest request, CancellationToken cancellationToken = default);

    Task DeleteAsync(long id, CancellationToken cancellationToken = default);

    Task<EmailAccountResponse> SetStatusAsync(long id, bool isActive, CancellationToken cancellationToken = default);

    Task TestAsync(long id, string toEmail, CancellationToken cancellationToken = default);

    Task<List<EmailRoutingRuleResponse>> GetRoutingAsync(CancellationToken cancellationToken = default);

    Task<EmailRoutingRuleResponse> UpdateRoutingAsync(string emailType, UpdateEmailRoutingRuleRequest request, CancellationToken cancellationToken = default);
}

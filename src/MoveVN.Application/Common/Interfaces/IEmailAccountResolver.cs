using MoveVN.Domain.Entities;

namespace MoveVN.Application.Common.Interfaces;

public interface IEmailAccountResolver
{
    Task<EmailAccount?> ResolveAsync(string emailType, CancellationToken cancellationToken = default);
    Task<EmailAccount?> GetByIdAsync(long id, CancellationToken cancellationToken = default);
}

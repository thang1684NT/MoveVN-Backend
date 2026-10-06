using MoveVN.Domain.Entities;

namespace MoveVN.Application.Interfaces;

public interface IRefreshTokenRepository
{
    Task AddAsync(RefreshToken refreshToken, CancellationToken cancellationToken = default);
    Task<RefreshToken?> GetByHashAsync(string tokenHash, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RefreshToken>> GetActiveByUserIdAsync(long userId, CancellationToken cancellationToken = default);
    Task<RefreshToken?> GetByAccessTokenJtiAsync(string accessTokenJti, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RefreshToken>> GetUnexpiredByUserIdAsync(long userId, CancellationToken cancellationToken = default);
    void Update(RefreshToken refreshToken);
}

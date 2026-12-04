using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Documents.Interfaces;
using MoveVN.Domain.Enums;

namespace MoveVN.Application.Modules.Documents.Services;

/// <summary>
/// Resolves an authenticated, per-record document image request. Access is checked on the
/// owning record (the verification request or the vehicle), never on the role alone.
/// </summary>
public class DocumentAccessService : IDocumentAccessService
{
    private readonly ICurrentUserContext _currentUser;
    private readonly IUserRepository _userRepository;
    private readonly IVehicleCatalogRepository _vehicleRepository;
    private readonly IRoleRepository _roleRepository;
    private readonly IEncryptionService _encryption;
    private readonly IDocumentImageStorage _storage;
    private readonly ILogger<DocumentAccessService> _logger;

    public DocumentAccessService(
        ICurrentUserContext currentUser,
        IUserRepository userRepository,
        IVehicleCatalogRepository vehicleRepository,
        IRoleRepository roleRepository,
        IEncryptionService encryption,
        IDocumentImageStorage storage,
        ILogger<DocumentAccessService> logger)
    {
        _currentUser = currentUser;
        _userRepository = userRepository;
        _vehicleRepository = vehicleRepository;
        _roleRepository = roleRepository;
        _encryption = encryption;
        _storage = storage;
        _logger = logger;
    }

    public async Task<DocumentImageContent> GetVerificationImageAsync(
        long verificationRequestId, string side, CancellationToken cancellationToken = default)
    {
        var userId = _currentUser.UserId ?? throw new AppException(ErrorCode.UNAUTHORIZED);

        var request = await _userRepository.GetVerificationRequestByIdAsync(verificationRequestId, cancellationToken)
            ?? throw new AppException(ErrorCode.NOT_FOUND);
        if (request.DeletedAt is not null)
            throw new AppException(ErrorCode.NOT_FOUND);

        if (request.UserId != userId && !await CanReviewDocumentsAsync(userId, cancellationToken))
            throw new AppException(ErrorCode.FORBIDDEN);

        var (publicId, url) = (side ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "front" => (request.FrontImagePublicId, request.FrontImageUrl),
            "back" => (request.BackImagePublicId, request.BackImageUrl),
            "selfie" => (null, request.SelfieUrl),
            _ => throw new AppException(ErrorCode.VALIDATION_ERROR, ["Loại ảnh giấy tờ không hợp lệ."])
        };

        return await LoadAsync(publicId, url, cancellationToken);
    }

    public async Task<DocumentImageContent> GetVehicleDocumentImageAsync(
        long vehicleDocumentId, CancellationToken cancellationToken = default)
    {
        var userId = _currentUser.UserId ?? throw new AppException(ErrorCode.UNAUTHORIZED);

        var document = await _vehicleRepository.VehicleDocuments
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == vehicleDocumentId, cancellationToken)
            ?? throw new AppException(ErrorCode.NOT_FOUND);
        if (document.DeletedAt is not null)
            throw new AppException(ErrorCode.NOT_FOUND);

        var vehicle = await _vehicleRepository.GetVehicleByIdAsync(document.VehicleId, cancellationToken)
            ?? throw new AppException(ErrorCode.NOT_FOUND);

        if (vehicle.OwnerId != userId && !await CanReviewDocumentsAsync(userId, cancellationToken))
            throw new AppException(ErrorCode.FORBIDDEN);

        return await LoadAsync(document.FilePublicId, document.FileUrl, cancellationToken);
    }

    private async Task<bool> CanReviewDocumentsAsync(long userId, CancellationToken cancellationToken)
    {
        var roles = await _roleRepository.GetUserRoleNamesAsync(userId, cancellationToken);
        return roles.Any(role => string.Equals(role, UserRoleType.Staff.ToString(), StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, UserRoleType.Admin.ToString(), StringComparison.OrdinalIgnoreCase));
    }

    private async Task<DocumentImageContent> LoadAsync(string? publicId, string? url, CancellationToken cancellationToken)
    {
        var decryptedPublicId = _encryption.Decrypt(publicId);
        var decryptedUrl = _encryption.Decrypt(url);
        if (string.IsNullOrWhiteSpace(decryptedPublicId) && string.IsNullOrWhiteSpace(decryptedUrl))
            throw new AppException(ErrorCode.NOT_FOUND);

        try
        {
            return await _storage.LoadAsync(decryptedPublicId, decryptedUrl, cancellationToken);
        }
        catch (AppException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Never log the reference itself; it identifies a private document.
            _logger.LogWarning("Unable to load a verification document image ({ErrorType}).", ex.GetType().Name);
            throw new AppException(ErrorCode.NOT_FOUND, ["Không tải được ảnh giấy tờ."]);
        }
    }
}

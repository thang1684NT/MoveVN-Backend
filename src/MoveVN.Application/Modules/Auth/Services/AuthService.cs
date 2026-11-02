using System.Net.Http.Json;
using AutoMapper;
using Google.Apis.Auth;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Auth.DTOs;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;

namespace MoveVN.Application.Modules.Auth.Services;

public class AuthService : IAuthService
{
    private readonly IUserRepository _userRepository;
    private readonly IRoleRepository _roleRepository;
    private readonly IRefreshTokenService _refreshTokenService;
    private readonly IOtpService _otpService;
    private readonly IPasswordHasherService _passwordHasherService;
    private readonly IJwtTokenService _jwtTokenService;
    private readonly ITokenSessionService _tokenSessionService;
    private readonly ICurrentUserContext _currentUserContext;
    private readonly IAuthActivityLogger _activityLogger;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IMapper _mapper;
    private readonly IConfiguration _configuration;
    private readonly GoogleAuthOptions _googleAuthOptions;
    private readonly ILogger<AuthService> _logger;

    public AuthService(
        IUserRepository userRepository,
        IRoleRepository roleRepository,
        IRefreshTokenService refreshTokenService,
        IOtpService otpService,
        IPasswordHasherService passwordHasherService,
        IJwtTokenService jwtTokenService,
        ITokenSessionService tokenSessionService,
        ICurrentUserContext currentUserContext,
        IAuthActivityLogger activityLogger,
        IUnitOfWork unitOfWork,
        IMapper mapper,
        IConfiguration configuration,
        GoogleAuthOptions googleAuthOptions,
        ILogger<AuthService> logger)
    {
        _userRepository = userRepository;
        _roleRepository = roleRepository;
        _refreshTokenService = refreshTokenService;
        _otpService = otpService;
        _passwordHasherService = passwordHasherService;
        _jwtTokenService = jwtTokenService;
        _tokenSessionService = tokenSessionService;
        _currentUserContext = currentUserContext;
        _activityLogger = activityLogger;
        _unitOfWork = unitOfWork;
        _mapper = mapper;
        _configuration = configuration;
        _googleAuthOptions = googleAuthOptions;
        _logger = logger;
    }

    public async Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Password != request.ConfirmPassword)
        {
            throw new AppException(ErrorCode.PASSWORD_CONFIRM_MISMATCH);
        }

        if (await _userRepository.ExistsByEmailAsync(request.Email, cancellationToken))
        {
            throw new AppException(ErrorCode.EMAIL_EXISTED);
        }

        if (await _userRepository.ExistsByPhoneAsync(request.Phone, cancellationToken))
        {
            throw new AppException(ErrorCode.PHONE_EXISTED);
        }

        if (!Enum.TryParse<UserRoleType>(request.Role, true, out var roleType)
            || roleType is UserRoleType.Admin or UserRoleType.Staff)
        {
            throw new AppException(ErrorCode.INVALID_ROLE);
        }

        var role = await _roleRepository.GetByNameAsync(roleType, cancellationToken)
            ?? throw new AppException(ErrorCode.INVALID_ROLE);

        var user = new User
        {
            Email = request.Email.Trim().ToLowerInvariant(),
            FullName = request.FullName.Trim(),
            Phone = request.Phone.Trim(),
            PasswordHash = _passwordHasherService.Hash(request.Password),
            Status = UserStatus.Pending.ToString(),
            IsEmailVerified = false,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        await _userRepository.AddAsync(user, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await _roleRepository.AddUserRoleAsync(new UserRole
        {
            UserId = user.Id,
            RoleId = role.Id,
            AssignedAt = DateTime.UtcNow
        }, cancellationToken);

        if (roleType == UserRoleType.Customer)
        {
            await _userRepository.AddCustomerProfileAsync(new CustomerProfile { UserId = user.Id }, cancellationToken);
        }
        else if (roleType == UserRoleType.Owner)
        {
            await _userRepository.AddOwnerProfileAsync(new OwnerProfile { UserId = user.Id }, cancellationToken);
        }

        await _otpService.CreateOtpAsync(user.Email, OtpPurpose.Register, user.Id, null, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await _activityLogger.LogAsync(user.Id, user.Email, AuthEventType.RegisterRequested, null, null, cancellationToken: cancellationToken);

        var userResponse = _mapper.Map<AuthUserResponse>(user);
        userResponse.Roles = [roleType.ToString()];

        return new AuthResponse
        {
            User = userResponse
        };
    }

    public async Task VerifyOtpAsync(VerifyOtpRequest request, CancellationToken cancellationToken = default)
    {
        var purpose = ParseOtpPurpose(request.Purpose);
        await _otpService.VerifyOtpAsync(request.Email, request.Otp, purpose, cancellationToken);

        if (purpose is OtpPurpose.Register or OtpPurpose.VerifyEmail)
        {
            var user = await _userRepository.GetByEmailAsync(request.Email, cancellationToken)
                ?? throw new AppException(ErrorCode.USER_NOT_FOUND);

            user.IsEmailVerified = true;
            user.Status = UserStatus.Active.ToString();
            user.UpdatedAt = DateTime.UtcNow;
            _userRepository.Update(user);
            await _activityLogger.LogAsync(user.Id, user.Email, AuthEventType.OtpVerified, null, null, cancellationToken: cancellationToken);
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
    }

    public async Task ResendOtpAsync(ResendOtpRequest request, CancellationToken cancellationToken = default)
    {
        var user = await _userRepository.GetByEmailAsync(request.Email, cancellationToken);

        // Không phân biệt email tồn tại hay không: cùng một phản hồi thành công,
        // tránh dùng endpoint này để dò tài khoản.
        if (user is null)
        {
            return;
        }

        await _otpService.CreateOtpAsync(user.Email, ParseOtpPurpose(request.Purpose), user.Id, null, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
    }

    public async Task<AuthResponse> GoogleLoginAsync(GoogleLoginRequest request, CancellationToken cancellationToken = default)
    {
        // Ưu tiên luồng chuẩn IdToken (JWT verify). AccessToken chỉ là fallback tương thích cũ.
        GoogleAccountInfo googleUser;
        if (!string.IsNullOrWhiteSpace(request.IdToken))
        {
            googleUser = await VerifyGoogleIdTokenAsync(request.IdToken, cancellationToken);
        }
        else if (!string.IsNullOrWhiteSpace(request.AccessToken))
        {
            googleUser = await VerifyGoogleAccessTokenLegacyAsync(request.AccessToken, cancellationToken);
        }
        else
        {
            throw new AppException(ErrorCode.GOOGLE_AUTH_FAILED);
        }

        var email = googleUser.Email.Trim().ToLowerInvariant();
        var user = await _userRepository.GetByEmailAsync(email, cancellationToken);

        if (user is null)
        {
            var role = await _roleRepository.GetByNameAsync(UserRoleType.Customer, cancellationToken)
                ?? throw new AppException(ErrorCode.INVALID_ROLE);

            user = new User
            {
                Email = email,
                FullName = googleUser.Name ?? email,
                AvatarUrl = googleUser.Picture,
                ExternalId = googleUser.Sub,
                AuthProvider = "Google",
                Status = UserStatus.Active.ToString(),
                IsEmailVerified = true,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            await _userRepository.AddAsync(user, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            await _roleRepository.AddUserRoleAsync(new UserRole
            {
                UserId = user.Id,
                RoleId = role.Id,
                AssignedAt = DateTime.UtcNow
            }, cancellationToken);

            await _userRepository.AddCustomerProfileAsync(new CustomerProfile { UserId = user.Id }, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        else
        {
            if (user.Status == UserStatus.Suspended.ToString())
            {
                throw new AppException(ErrorCode.USER_SUSPENDED);
            }

            if (user.Status == UserStatus.Deleted.ToString())
            {
                throw new AppException(ErrorCode.USER_DELETED);
            }

            // Chặn gộp nhầm: email đã gắn với 1 Google Sub khác thì từ chối,
            // tránh tài khoản Google lạ chiếm email có sẵn.
            if (!string.IsNullOrWhiteSpace(user.ExternalId) && user.ExternalId != googleUser.Sub)
            {
                _logger.LogWarning("GoogleLogin rejected: reason=SubjectMismatch.");
                throw new AppException(ErrorCode.GOOGLE_AUTH_FAILED);
            }

            user.ExternalId ??= googleUser.Sub;
            user.AuthProvider ??= "Google";
            user.AvatarUrl ??= googleUser.Picture;
            // Google đã xác thực email (check ở Verify*) nên đánh dấu verified.
            user.IsEmailVerified = true;
        }

        user.LastLoginAt = DateTime.UtcNow;
        user.LastSeenAt = DateTime.UtcNow;
        user.UpdatedAt = DateTime.UtcNow;
        _userRepository.Update(user);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var sessionId = Guid.NewGuid().ToString("N");
        var response = await CreateAuthResponseAsync(user, sessionId, request.UserAgent, request.IpAddress, cancellationToken);
        await _activityLogger.LogAsync(user.Id, user.Email, AuthEventType.GoogleLogin, request.IpAddress, request.UserAgent, sessionId, cancellationToken: cancellationToken);
        return response;
    }

    private static string? FirstNonEmpty(params string?[] values)
    {
        return values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
    }

    private sealed record GoogleAccountInfo(string Sub, string? Name, string Email, string? Picture);

    private async Task<GoogleAccountInfo> VerifyGoogleIdTokenAsync(string idToken, CancellationToken cancellationToken)
    {
        // ClientId đã chốt lúc startup (GoogleAuthOptions). Fallback đọc trực tiếp
        // giữ lại để đề phòng, nhưng nguồn chính là singleton.
        // Dùng FirstNonEmpty thay vì ??: appsettings.json có "Google:ClientId": ""
        // (chuỗi rỗng, không phải null) sẽ làm ?? dừng lại sai chỗ.
        var clientId = FirstNonEmpty(
            _googleAuthOptions.ClientId,
            _configuration["Google:ClientId"],
            _configuration["GOOGLE_CLIENT_ID"],
            Environment.GetEnvironmentVariable("GOOGLE_CLIENT_ID"));
        if (string.IsNullOrWhiteSpace(clientId))
        {
            _logger.LogError("GoogleLogin rejected: reason=MissingClientId.");
            throw new AppException(ErrorCode.GOOGLE_AUTH_FAILED);
        }

        GoogleJsonWebSignature.Payload payload;
        try
        {
            payload = await GoogleJsonWebSignature.ValidateAsync(
                idToken,
                new GoogleJsonWebSignature.ValidationSettings
                {
                    Audience = new[] { clientId }
                });
        }
        catch (AppException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // ValidateAsync cần internet để tải Google certs + check chữ ký/aud/iss/exp.
            // Log reason server-side, client vẫn chỉ nhận 401 chung.
            _logger.LogWarning(ex, "GoogleLogin rejected: reason=InvalidIdToken.");
            throw new AppException(ErrorCode.GOOGLE_AUTH_FAILED);
        }

        // ValidateAsync đã check chữ ký + iss + aud + exp. Chỉ cần thêm email_verified.
        if (string.IsNullOrWhiteSpace(payload.Email) || payload.EmailVerified != true)
        {
            _logger.LogWarning("GoogleLogin rejected: reason=EmailNotVerifiedOrMissing.");
            throw new AppException(ErrorCode.GOOGLE_AUTH_FAILED);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new GoogleAccountInfo(payload.Subject, payload.Name, payload.Email, payload.Picture);
    }

    private static async Task<GoogleAccountInfo> VerifyGoogleAccessTokenLegacyAsync(string accessToken, CancellationToken cancellationToken)
    {
        // Fallback cho FE/Mobile cũ chưa chuyển sang IdToken. Vẫn check email_verified
        // để không nhận email chưa xác thực. Luồng này sẽ bị xóa sau khi FE xong.
        try
        {
            using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            var info = await httpClient.GetFromJsonAsync<GoogleUserInfoLegacy>(
                $"https://www.googleapis.com/oauth2/v3/userinfo?access_token={Uri.EscapeDataString(accessToken)}",
                cancellationToken) ?? throw new AppException(ErrorCode.GOOGLE_AUTH_FAILED);

            if (string.IsNullOrWhiteSpace(info.Email) || (info.EmailVerified != true && info.VerifiedEmail != true))
            {
                throw new AppException(ErrorCode.GOOGLE_AUTH_FAILED);
            }

            return new GoogleAccountInfo(info.Sub, info.Name, info.Email, info.Picture);
        }
        catch (AppException)
        {
            throw;
        }
        catch
        {
            throw new AppException(ErrorCode.GOOGLE_AUTH_FAILED);
        }
    }

    private sealed record GoogleUserInfoLegacy
    {
        public string Sub { get; init; } = string.Empty;
        public string? Name { get; init; }
        public string? Email { get; init; }
        public string? Picture { get; init; }
        [System.Text.Json.Serialization.JsonPropertyName("email_verified")]
        public bool? EmailVerified { get; init; }
        [System.Text.Json.Serialization.JsonPropertyName("verified_email")]
        public bool? VerifiedEmail { get; init; }
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default)
    {
        var user = await _userRepository.GetByEmailAsync(request.Email, cancellationToken);
        if (user is null || user.PasswordHash is null || !_passwordHasherService.Verify(user.PasswordHash, request.Password))
        {
            await _activityLogger.LogAsync(null, request.Email, AuthEventType.LoginFailed, request.IpAddress, request.UserAgent, cancellationToken: cancellationToken);
            throw new AppException(ErrorCode.INVALID_CREDENTIALS);
        }

        EnsureCanLogin(user);

        user.LastLoginAt = DateTime.UtcNow;
        user.LastSeenAt = DateTime.UtcNow;
        user.UpdatedAt = DateTime.UtcNow;
        _userRepository.Update(user);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var sessionId = Guid.NewGuid().ToString("N");
        var response = await CreateAuthResponseAsync(user, sessionId, request.UserAgent, request.IpAddress, cancellationToken);
        await _activityLogger.LogAsync(user.Id, user.Email, AuthEventType.LoginSucceeded, request.IpAddress, request.UserAgent, sessionId, cancellationToken: cancellationToken);
        return response;
    }

    public async Task<AuthResponse> RefreshTokenAsync(RefreshTokenRequest request, CancellationToken cancellationToken = default)
    {
        var oldToken = await _refreshTokenService.ValidateAsync(request.RefreshToken, cancellationToken);
        var user = await _userRepository.GetByIdAsync(oldToken.UserId, cancellationToken)
            ?? throw new AppException(ErrorCode.USER_NOT_FOUND);

        EnsureCanLogin(user);
        oldToken.RevokedAt = DateTime.UtcNow;

        // Thu hồi access-token cũ ngay khi rotation: R1 đã mark revoked trong DB,
        // xóa nốt key Redis của A1 để 2 đường check đồng thuận (trước đây A1 sống tới hết hạn).
        // Best-effort: DB mark là lưới an toàn nếu Redis rớt.
        if (!string.IsNullOrWhiteSpace(oldToken.AccessTokenJti))
        {
            await _tokenSessionService.RevokeAsync(oldToken.AccessTokenJti, cancellationToken);
        }

        var sessionId = string.IsNullOrWhiteSpace(oldToken.SessionId)
            ? Guid.NewGuid().ToString("N")
            : oldToken.SessionId;
        return await CreateAuthResponseAsync(
            user,
            sessionId,
            oldToken.DeviceInfo ?? request.UserAgent,
            oldToken.IpAddress ?? request.IpAddress,
            cancellationToken);
    }

    public async Task LogoutAsync(LogoutRequest request, CancellationToken cancellationToken = default)
    {
        // Thu hồi cả access-token (jti trong Redis) lẫn refresh-token.
        // Thứ tự: lấy jti từ refresh-token trước, revoke jti, rồi mới revoke refresh.
        var stored = await _refreshTokenService.ValidateAsync(request.RefreshToken, cancellationToken);
        if (!string.IsNullOrWhiteSpace(stored.AccessTokenJti))
        {
            await _tokenSessionService.RevokeAsync(stored.AccessTokenJti, cancellationToken);
        }

        await _refreshTokenService.RevokeAsync(request.RefreshToken, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
    }

    public async Task ForgotPasswordAsync(ForgotPasswordRequest request, CancellationToken cancellationToken = default)
    {
        var user = await _userRepository.GetByEmailAsync(request.Email, cancellationToken);

        // Luôn trả thành công như nhau để không tiết lộ email nào đã đăng ký.
        if (user is null)
        {
            return;
        }

        await _otpService.CreateOtpAsync(user.Email, OtpPurpose.ForgotPassword, user.Id, null, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await _activityLogger.LogAsync(user.Id, user.Email, AuthEventType.PasswordResetRequested, null, null, cancellationToken: cancellationToken);
    }

    public async Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken cancellationToken = default)
    {
        if (request.NewPassword != request.ConfirmPassword)
        {
            throw new AppException(ErrorCode.PASSWORD_CONFIRM_MISMATCH);
        }

        // Email không tồn tại trả cùng lỗi với OTP sai, để reset không thành kênh dò tài khoản.
        var user = await _userRepository.GetByEmailAsync(request.Email, cancellationToken)
            ?? throw new AppException(ErrorCode.OTP_FAIL);

        await _otpService.VerifyOtpAsync(user.Email, request.Otp, OtpPurpose.ForgotPassword, cancellationToken);
        user.PasswordHash = _passwordHasherService.Hash(request.NewPassword);
        user.UpdatedAt = DateTime.UtcNow;
        _userRepository.Update(user);
        await _refreshTokenService.RevokeAllByUserIdAsync(user.Id, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await _activityLogger.LogAsync(user.Id, user.Email, AuthEventType.PasswordResetCompleted, null, null, cancellationToken: cancellationToken);
    }

    public async Task ChangePasswordAsync(ChangePasswordRequest request, CancellationToken cancellationToken = default)
    {
        if (_currentUserContext.UserId is not { } userId)
        {
            throw new AppException(ErrorCode.UNAUTHORIZED);
        }

        if (request.NewPassword != request.ConfirmPassword)
        {
            throw new AppException(ErrorCode.PASSWORD_CONFIRM_MISMATCH);
        }

        var user = await _userRepository.GetByIdAsync(userId, cancellationToken)
            ?? throw new AppException(ErrorCode.USER_NOT_FOUND);

        if (user.PasswordHash is null || !_passwordHasherService.Verify(user.PasswordHash, request.CurrentPassword))
        {
            throw new AppException(ErrorCode.PASSWORD_INCORRECT);
        }

        user.PasswordHash = _passwordHasherService.Hash(request.NewPassword);
        user.UpdatedAt = DateTime.UtcNow;
        _userRepository.Update(user);
        await _refreshTokenService.RevokeAllByUserIdAsync(user.Id, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await _activityLogger.LogAsync(user.Id, user.Email, AuthEventType.PasswordChanged, null, null, cancellationToken: cancellationToken);
    }

    public async Task AdminResetPasswordAsync(AdminResetPasswordRequest request, CancellationToken cancellationToken = default)
    {
        if (request.NewPassword != request.ConfirmPassword)
        {
            throw new AppException(ErrorCode.PASSWORD_CONFIRM_MISMATCH);
        }

        var user = await _userRepository.GetByEmailAsync(request.Email, cancellationToken)
            ?? throw new AppException(ErrorCode.USER_NOT_FOUND);

        user.PasswordHash = _passwordHasherService.Hash(request.NewPassword);
        user.UpdatedAt = DateTime.UtcNow;
        _userRepository.Update(user);
        // Admin cưỡng chế đổi mật khẩu (nghi lộ pass) -> đá toàn bộ session cũ,
        // gồm refresh-token DB + access-token jti trong Redis.
        await _refreshTokenService.RevokeAllByUserIdAsync(user.Id, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await _activityLogger.LogAsync(user.Id, user.Email, AuthEventType.PasswordForceReset, null, null, cancellationToken: cancellationToken);
    }

    public async Task<AuthUserResponse> GetCurrentUserAsync(CancellationToken cancellationToken = default)
    {
        if (_currentUserContext.UserId is not { } userId)
        {
            throw new AppException(ErrorCode.UNAUTHORIZED);
        }

        var user = await _userRepository.GetByIdAsync(userId, cancellationToken)
            ?? throw new AppException(ErrorCode.USER_NOT_FOUND);

        return await MapUserAsync(user, cancellationToken);
    }

    private async Task<AuthResponse> CreateAuthResponseAsync(
        User user,
        string sessionId,
        string? userAgent,
        string? ipAddress,
        CancellationToken cancellationToken)
    {
        var roles = await _roleRepository.GetUserRoleNamesAsync(user.Id, cancellationToken);
        var refreshToken = await _refreshTokenService.CreateAsync(user.Id, userAgent, sessionId, ipAddress, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var userResponse = _mapper.Map<AuthUserResponse>(user);
        userResponse.Roles = roles;

        var token = _jwtTokenService.GenerateToken(user.Id, user.Email, roles, refreshToken.PlainToken, refreshToken.Entity.ExpiresAt);
        token.SessionId = sessionId;
        refreshToken.Entity.AccessTokenJti = token.AccessTokenJti;
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await _tokenSessionService.StoreAsync(userResponse, token, cancellationToken);

        return new AuthResponse
        {
            Token = token,
            User = userResponse
        };
    }

    private async Task<AuthUserResponse> MapUserAsync(User user, CancellationToken cancellationToken)
    {
        var response = _mapper.Map<AuthUserResponse>(user);
        response.Roles = await _roleRepository.GetUserRoleNamesAsync(user.Id, cancellationToken);
        return response;
    }

    private static void EnsureCanLogin(User user)
    {
        if (user.Status == UserStatus.Suspended.ToString())
        {
            throw new AppException(ErrorCode.USER_SUSPENDED);
        }

        if (user.Status == UserStatus.Deleted.ToString())
        {
            throw new AppException(ErrorCode.USER_DELETED);
        }

        if (!user.IsEmailVerified)
        {
            throw new AppException(ErrorCode.EMAIL_NOT_VERIFIED);
        }
    }

    private static OtpPurpose ParseOtpPurpose(string purpose)
    {
        return Enum.TryParse<OtpPurpose>(purpose, true, out var parsed)
            ? parsed
            : throw new AppException(ErrorCode.OTP_FAIL);
    }
}

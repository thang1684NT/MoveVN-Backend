using MoveVN.Application.Common.Models;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Modules.Users.DTOs;
using MoveVN.Application.Modules.Users.Interfaces;
using MoveVN.Application.Modules.Auth.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MoveVN.Api.Controllers;

[Authorize]
[Route("api/users")]
public class UsersController : BaseApiController
{
    private readonly IUserService _userService;
    private readonly IPublicUserProfileService _publicProfileService;
    private readonly ICurrentUserContext _currentUser;

    public UsersController(
        IUserService userService,
        IPublicUserProfileService publicProfileService,
        ICurrentUserContext currentUser)
    {
        _userService = userService;
        _publicProfileService = publicProfileService;
        _currentUser = currentUser;
    }

    [AllowAnonymous]
    [HttpGet("{id:long}/profile")]
    public async Task<ActionResult<ApiResponse<PublicUserProfileResponse>>> GetPublicProfile(long id, CancellationToken cancellationToken)
    {
        var result = await _publicProfileService.GetProfileAsync(id, cancellationToken);
        return Ok(ApiResponse<PublicUserProfileResponse>.Succeeded(result));
    }

    [AllowAnonymous]
    [HttpGet("{id:long}/profile/reviews")]
    public async Task<ActionResult<ApiResponse<PublicProfileReviewsPageResponse>>> GetPublicProfileReviews(
        long id,
        [FromQuery] string role = "customer",
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 5,
        [FromQuery] byte? rating = null,
        [FromQuery] string sort = "recent",
        CancellationToken cancellationToken = default)
    {
        var normalizedRole = role.Trim().ToLowerInvariant();
        if (normalizedRole is not ("owner" or "customer"))
            return BadRequest(ApiResponse<object>.Failed("USER_9002", "Role must be owner or customer."));
        if (page < 1 || pageSize is < 1 or > 20)
            return BadRequest(ApiResponse<object>.Failed("USER_9002", "Page must be positive and pageSize must be between 1 and 20."));
        if (rating is < 1 or > 5)
            return BadRequest(ApiResponse<object>.Failed("USER_9002", "Rating must be between 1 and 5."));

        var normalizedSort = sort.Trim().ToLowerInvariant();
        if (normalizedSort is not ("recent" or "highest" or "lowest"))
            return BadRequest(ApiResponse<object>.Failed("USER_9002", "Sort must be recent, highest, or lowest."));

        var result = await _publicProfileService.GetReviewsAsync(
            id, normalizedRole == "owner", page, pageSize, rating, normalizedSort, cancellationToken);
        return Ok(ApiResponse<PublicProfileReviewsPageResponse>.Succeeded(result));
    }

    [HttpPost("me/avatar")]
    public async Task<ActionResult<ApiResponse<object>>> UploadAvatar(
        IFormFile file,
        CancellationToken cancellationToken = default)
    {
        if (file is null || file.Length == 0)
            return BadRequest(ApiResponse<object>.Failed("USER_9001", "Avatar file is required."));

        var allowedExtensions = new[] { ".jpg", ".jpeg", ".png", ".webp" };
        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!allowedExtensions.Contains(extension))
            return BadRequest(ApiResponse<object>.Failed("USER_9001", "Only JPG, PNG, or WebP images are allowed."));

        const int maxSize = 5 * 1024 * 1024;
        if (file.Length > maxSize)
            return BadRequest(ApiResponse<object>.Failed("USER_9001", "Avatar must be under 5MB."));

        await using var stream = file.OpenReadStream();
        var url = await _userService.UploadAvatarAsync(stream, file.FileName, cancellationToken);
        return Success<object>(new { url });
    }

    [HttpGet("me")]
    public async Task<ActionResult<ApiResponse<UserResponse>>> GetCurrentProfile(CancellationToken cancellationToken)
    {
        var result = await _userService.GetCurrentProfileAsync(cancellationToken);
        return Ok(ApiResponse<UserResponse>.Succeeded(result));
    }

    [HttpPut("me/profile")]
    public async Task<ActionResult<ApiResponse<UserResponse>>> UpdateCurrentProfile(
        UpdateProfileRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _userService.UpdateCurrentProfileAsync(request, cancellationToken);
        return Ok(ApiResponse<UserResponse>.Succeeded(result, "Profile updated successfully."));
    }

    [HttpGet("{id:long}")]
    public async Task<ActionResult<ApiResponse<UserResponse>>> GetById(long id, CancellationToken cancellationToken)
    {
        if (_currentUser.UserId != id)
            return Forbid();

        var result = await _userService.GetByIdAsync(id, cancellationToken);
        return Ok(ApiResponse<UserResponse>.Succeeded(result));
    }}

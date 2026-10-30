using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Api.Controllers;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Users.DTOs;
using MoveVN.Application.Modules.Users.Interfaces;

namespace MoveVN.Tests;

public class UsersControllerPrivacyTests
{
    [Fact]
    public async Task GetById_rejects_another_user_without_loading_their_profile()
    {
        var users = new RecordingUserService();
        var controller = new UsersController(users, new StubPublicProfileService(), new StubCurrentUserContext(10));

        var response = await controller.GetById(11, CancellationToken.None);

        Assert.IsType<ForbidResult>(response.Result);
        Assert.Null(users.RequestedId);
    }

    [Fact]
    public async Task GetById_preserves_access_to_own_full_profile()
    {
        var users = new RecordingUserService();
        var controller = new UsersController(users, new StubPublicProfileService(), new StubCurrentUserContext(10));

        var response = await controller.GetById(10, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(response.Result);
        var payload = Assert.IsType<ApiResponse<UserResponse>>(ok.Value);
        Assert.Equal(10, users.RequestedId);
        Assert.Equal("owner@example.com", payload.Data?.Email);
        Assert.Equal("0900000000", payload.Data?.Phone);
    }

    [Fact]
    public async Task Public_profile_response_does_not_serialize_contact_details()
    {
        var controller = new UsersController(
            new RecordingUserService(),
            new StubPublicProfileService(),
            new StubCurrentUserContext(null));

        var response = await controller.GetPublicProfile(11, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(response.Result);
        var json = JsonSerializer.Serialize(ok.Value);
        Assert.DoesNotContain("\"Email\"", json);
        Assert.DoesNotContain("\"Phone\"", json);
    }

    private sealed class StubCurrentUserContext(long? userId) : ICurrentUserContext
    {
        public long? UserId => userId;
    }

    private sealed class StubPublicProfileService : IPublicUserProfileService
    {
        public Task<PublicUserProfileResponse> GetProfileAsync(long userId, CancellationToken cancellationToken = default)
            => Task.FromResult(new PublicUserProfileResponse { UserId = userId, FullName = "Public user" });

        public Task<PublicProfileReviewsPageResponse> GetReviewsAsync(
            long userId, bool revieweeIsOwner, int page, int pageSize, byte? rating, string sort,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new PublicProfileReviewsPageResponse { Page = page, PageSize = pageSize });
    }

    private sealed class RecordingUserService : IUserService
    {
        public long? RequestedId { get; private set; }

        public Task<UserResponse> GetByIdAsync(long userId, CancellationToken cancellationToken = default)
        {
            RequestedId = userId;
            return Task.FromResult(new UserResponse
            {
                UserId = userId,
                Email = "owner@example.com",
                Phone = "0900000000"
            });
        }

        public Task<UserResponse> GetCurrentProfileAsync(CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<UserResponse> UpdateCurrentProfileAsync(UpdateProfileRequest request, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<string> UploadAvatarAsync(Stream fileStream, string fileName, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
    }
}

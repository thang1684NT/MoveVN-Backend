using System.Net;
using System.Reflection;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MoveVN.Api.Controllers;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.Reviews.Interfaces;
using MoveVN.Application.Modules.Reviews.Services;
using MoveVN.Application.Modules.Users.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;

namespace MoveVN.Tests;

public class ReviewReplyTests
{
    [Theory]
    [InlineData(1, 10, "Customer", 20)]
    [InlineData(2, 20, "Owner", 10)]
    public async Task RecipientCanReply_PersistAndReadAcrossBookingVehicleAndProfile(long id, long actor, string type, long reviewer)
    {
        await using var f = await Fixture.Create();
        var response = await f.Service.ReplyAsync(id, actor, new() { Comment = "  Cảm ơn bạn!\nHẹn gặp lại.  " });
        response.ReviewType.Should().Be(type);
        response.Rating.Should().Be(4);
        response.Reply!.Comment.Should().Be("Cảm ơn bạn!\nHẹn gặp lại.");
        response.Reply.ReplierId.Should().Be(actor);
        response.Reply.Version.Should().Be(1);
        var created = response.Reply.CreatedAt;
        f.Db.ChangeTracker.Clear();
        (await f.Service.GetBookingReviewsAsync(77)).Single(r => r.Id == id).Reply!.Comment.Should().Be(response.Reply.Comment);
        var vehicleReviews = await f.Service.GetVehicleReviewsAsync(1);
        if (id == 1) vehicleReviews.Single().Reply!.Comment.Should().Be(response.Reply.Comment);
        else vehicleReviews.Single().Reply.Should().BeNull();
        var profile = await new PublicUserProfileService(f.Users, new VehicleCatalogRepository(f.Db), f.Repository).GetProfileAsync(actor);
        profile.Reviews.Single().Reply!.Comment.Should().Be(response.Reply.Comment);
        profile.Reviews.Single().Reply!.ReviewId.Should().Be(id);
        profile.Reviews.Single().Reply!.Version.Should().Be(1);
        var notification = f.Notifications.Sent.Values.Single();
        notification.UserId.Should().Be(reviewer);
        notification.Type.Should().Be("ReviewReply");
        notification.Title.Should().Contain("phản hồi");
        using var data = JsonDocument.Parse(notification.DataJson!);
        data.RootElement.GetProperty("targetPath").GetString().Should().Be("/booking/77");

        var updated = await f.Service.ReplyAsync(id, actor, new() { Comment = "Phản hồi đã sửa", Version = 1 });
        updated.Reply!.Id.Should().Be(response.Reply.Id);
        updated.Reply.CreatedAt.Should().Be(created);
        updated.Reply.Version.Should().Be(2);
        (await f.Db.ReviewReplies.CountAsync()).Should().Be(1);
        f.Notifications.Sent.Should().HaveCount(1);
        (await f.Db.Reviews.FindAsync(id))!.Rating.Should().Be(4);
    }

    [Theory]
    [InlineData(1, 20)] // author cannot respond to their own review
    [InlineData(1, 99)] // unrelated user
    [InlineData(2, 10)]
    public async Task WrongActorCannotCreateOrEditReply(long reviewId, long actor)
    {
        await using var f = await Fixture.Create();
        var error = await Assert.ThrowsAsync<AppException>(() => f.Service.ReplyAsync(reviewId, actor, new() { Comment = "Attempt" }));
        error.ErrorCode.Should().Be(ErrorCode.FORBIDDEN);
        (await f.Db.ReviewReplies.CountAsync()).Should().Be(0);
        await f.Service.ReplyAsync(1, 10, new() { Comment = "Original" });
        await Assert.ThrowsAsync<AppException>(() => f.Service.ReplyAsync(1, actor == 10 ? 99 : actor, new() { Comment = "Overwrite", Version = 1 }));
        (await f.Db.ReviewReplies.SingleAsync()).Comment.Should().Be("Original");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \n\t ")]
    public async Task EmptyReplyIsRejected(string? comment)
    {
        await using var f = await Fixture.Create();
        await Assert.ThrowsAsync<ValidationException>(() => f.Service.ReplyAsync(1, 10, new() { Comment = comment! }));
        (await f.Db.ReviewReplies.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task LengthLimitIsEnforcedAfterTrimming()
    {
        await using var f = await Fixture.Create();
        await Assert.ThrowsAsync<ValidationException>(() => f.Service.ReplyAsync(1, 10, new() { Comment = new string('a', 1001) }));
        (await f.Service.ReplyAsync(1, 10, new() { Comment = " " + new string('a', 1000) + " " })).Reply!.Comment.Length.Should().Be(1000);
    }

    [Fact]
    public async Task MissingHiddenUnfinishedOrInvalidParticipantReviewCannotBeRepliedTo()
    {
        await using var f = await Fixture.Create();
        await Assert.ThrowsAsync<NotFoundException>(() => f.Service.ReplyAsync(999, 10, new() { Comment = "Reply" }));
        var review = (await f.Db.Reviews.FindAsync(1L))!;
        review.IsPublic = false; await f.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<ValidationException>(() => f.Service.ReplyAsync(1, 10, new() { Comment = "Reply" }));
        review.IsPublic = true;
        var booking = (await f.Db.Bookings.FindAsync(77L))!;
        booking.Status = "Cancelled"; await f.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<ValidationException>(() => f.Service.ReplyAsync(1, 10, new() { Comment = "Reply" }));
        booking.Status = "Completed"; review.ReviewerId = 99; await f.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<AppException>(() => f.Service.ReplyAsync(1, 10, new() { Comment = "Reply" }));
        f.Notifications.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task HiddenReviewAlsoHidesItsReplyInAllReadPaths()
    {
        await using var f = await Fixture.Create();
        await f.Service.ReplyAsync(1, 10, new() { Comment = "Public reply" });
        (await f.Db.Reviews.FindAsync(1L))!.IsPublic = false; await f.Db.SaveChangesAsync();
        (await f.Service.GetBookingReviewsAsync(77)).Should().NotContain(r => r.Id == 1);
        (await f.Service.GetVehicleReviewsAsync(1)).Should().BeEmpty();
        (await f.Repository.GetRecentPublicReviewsByRevieweeIdAsync(10, 20)).Should().BeEmpty();
    }

    [Fact]
    public async Task StaleOrMissingVersionCannotOverwriteSavedReply()
    {
        await using var f = await Fixture.Create();
        await f.Service.ReplyAsync(1, 10, new() { Comment = "First" });
        foreach (int? version in new int?[] { null, 0, 9 })
        {
            var error = await Assert.ThrowsAsync<AppException>(() => f.Service.ReplyAsync(1, 10, new() { Comment = "Stale", Version = version }));
            error.ErrorCode.Should().Be(ErrorCode.REVIEW_REPLY_CONFLICT);
        }
        (await f.Db.ReviewReplies.SingleAsync()).Comment.Should().Be("First");
    }

    [Fact]
    public async Task ConcurrentUpdateIsRejectedByDatabaseToken()
    {
        await using var f = await Fixture.Create();
        await f.Service.ReplyAsync(1, 10, new() { Comment = "First" });
        await using var other = new AppDbContext(f.Options);
        var stale = (await new BookingRepository(other).GetReviewByIdAsync(1))!.Reply!;
        await f.Service.ReplyAsync(1, 10, new() { Comment = "Newest", Version = 1 });
        stale.Comment = "Stale update"; stale.Version++;
        var error = await Assert.ThrowsAsync<AppException>(() => new BookingRepository(other).SaveReviewReplyAsync());
        error.ErrorCode.Should().Be(ErrorCode.REVIEW_REPLY_CONFLICT);
        f.Db.ChangeTracker.Clear();
        (await f.Db.ReviewReplies.SingleAsync()).Comment.Should().Be("Newest");
    }

    [Fact]
    public async Task NotificationFailureDoesNotReportSavedReplyAsFailed_AndNextSaveRetriesWithoutDuplicates()
    {
        await using var f = await Fixture.Create(); f.Notifications.Fail = true;
        var saved = await f.Service.ReplyAsync(1, 10, new() { Comment = "Saved during outage" });
        saved.Reply!.Version.Should().Be(1);
        (await f.Db.ReviewReplies.SingleAsync()).Comment.Should().Be("Saved during outage");
        f.Notifications.Fail = false;
        await f.Service.ReplyAsync(1, 10, new() { Comment = "Retry notification", Version = 1 });
        await f.Service.ReplyAsync(1, 10, new() { Comment = "Edit again", Version = 2 });
        f.Notifications.Sent.Should().HaveCount(1);
    }

    [Fact]
    public void MigrationIsDiscoverableGeneratesOnlyReplyTableAndMatchesCurrentModel()
    {
        using var db = new DesignTimeDbContextFactory().CreateDbContext(["--offline"]);
        var migrations = db.Database.GetMigrations().ToList();
        // Later additive migrations may follow this one; find it by name instead of
        // assuming it is still the last migration in the assembly.
        var replyMigration = migrations.Single(m => m.EndsWith("_AddReviewReplies"));
        var replyIndex = migrations.IndexOf(replyMigration);
        replyIndex.Should().BeGreaterThan(0, "the reply migration needs a predecessor to diff against");
        db.Database.HasPendingModelChanges().Should().BeFalse();
        var sql = db.GetService<IMigrator>().GenerateScript(migrations[replyIndex - 1], replyMigration);
        sql.Should().Contain("CREATE TABLE \"ReviewReplies\"").And.Contain("UNIQUE INDEX \"IX_ReviewReplies_review_id\"");
        sql.Should().NotContain("ALTER TABLE").And.NotContain("DROP TABLE");
    }

    [Fact]
    public async Task RelationalStorageEnforcesOneReplyAndReplierReference()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        db.Users.Add(new() { Id = 10, Email = "owner@example.invalid", FullName = "Owner" });
        db.Reviews.Add(new() { Id = 1, BookingId = 77, ReviewerId = 20, RevieweeId = 10, Rating = 4 });
        db.ReviewReplies.Add(new() { ReviewId = 1, ReplierId = 10, Comment = "First" });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        db.ReviewReplies.Add(new() { ReviewId = 1, ReplierId = 10, Comment = "Duplicate" });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        db.ReviewReplies.Add(new() { ReviewId = 999, ReplierId = 10, Comment = "Missing review" });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Theory]
    [InlineData(null, 10, 1, HttpStatusCode.Unauthorized)]
    [InlineData("Admin", 10, 1, HttpStatusCode.Forbidden)]
    [InlineData("Staff", 10, 1, HttpStatusCode.Forbidden)]
    [InlineData("Owner", 10, 1, HttpStatusCode.OK)]
    [InlineData("Customer", 20, 2, HttpStatusCode.OK)]
    public async Task ReplyEndpointRequiresParticipantRolesAndUsesAuthenticatedId(string? role, long userId, int reviewId, HttpStatusCode expected)
    {
        await using var f = await Fixture.Create();
        var builder = WebApplication.CreateBuilder(); builder.WebHost.UseTestServer();
        builder.Services.AddControllers().AddApplicationPart(typeof(ReviewsController).Assembly);
        builder.Services.AddSingleton<IReviewService>(f.Service);
        builder.Services.AddHttpContextAccessor(); builder.Services.AddScoped<ICurrentUserContext, UserContext>();
        builder.Services.AddAuthentication("ReviewTest").AddScheme<AuthenticationSchemeOptions, Auth>("ReviewTest", _ => { });
        builder.Services.AddAuthorization();
        await using var app = builder.Build(); app.UseAuthentication(); app.UseAuthorization(); app.MapControllers(); await app.StartAsync();
        using var client = app.GetTestClient();
        if (role is not null) { client.DefaultRequestHeaders.Add("X-Test-Role", role); client.DefaultRequestHeaders.Add("X-Test-User", userId.ToString()); }
        var response = await client.PutAsJsonAsync($"/api/reviews/{reviewId}/reply", new { comment = "Authenticated response", replierId = 99 });
        response.StatusCode.Should().Be(expected);
        if (expected == HttpStatusCode.OK) (await f.Db.ReviewReplies.SingleAsync()).ReplierId.Should().Be(userId);
        else (await f.Db.ReviewReplies.CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public async Task ReviewListLoadsReviewerAndReplyAuthorsInOneBatch(int count)
    {
        await using var f = await Fixture.Create();
        f.Db.Reviews.RemoveRange(f.Db.Reviews);
        await f.Db.SaveChangesAsync();
        for (int i = 1; i <= count; i++)
        {
            f.Db.Reviews.Add(new Review { Id = i, BookingId = 77, ReviewerId = 20, RevieweeId = 10,
                VehicleId = 1, Rating = 4, IsPublic = true,
                Reply = new ReviewReply { ReplierId = 10, Comment = "Owner response" } });
        }
        await f.Db.SaveChangesAsync();
        var users = DispatchProxy.Create<IUserRepository, UserQueryCounter>();
        var counter = (UserQueryCounter)(object)users;
        counter.Target = f.Users;
        var service = new ReviewService(f.Repository, users, f.Notifications, NullLogger<ReviewService>.Instance);
        var result = await service.GetVehicleReviewsAsync(1);
        Assert.Equal(count, result.Count);
        Assert.All(result, item => { Assert.False(string.IsNullOrWhiteSpace(item.ReviewerName)); Assert.NotNull(item.Reply); });
        Assert.Equal(1, counter.BatchCalls);
        Assert.Equal(0, counter.SingleCalls);
        counter.BatchCalls = 0;
        Assert.Equal(count, (await service.GetBookingReviewsAsync(77)).Count);
        Assert.Equal(1, counter.BatchCalls);
        Assert.Equal(0, counter.SingleCalls);
    }

    public class UserQueryCounter : DispatchProxy
    {
        public IUserRepository Target { get; set; } = null!;
        public int BatchCalls { get; set; }
        public int SingleCalls { get; set; }
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name == nameof(IUserRepository.GetUsersByIdsAsync)) BatchCalls++;
            if (method.Name == nameof(IUserRepository.GetByIdAsync)) SingleCalls++;
            return method.Invoke(Target, args);
        }
    }

    private sealed class Fixture : IAsyncDisposable
    {
        public DbContextOptions<AppDbContext> Options { get; } = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        public AppDbContext Db { get; private set; } = null!;
        public Notifications Notifications { get; } = new();
        public BookingRepository Repository => new(Db);
        public UserRepository Users => new(Db, new Encryption());
        public ReviewService Service => new(Repository, Users, Notifications, NullLogger<ReviewService>.Instance);
        public static async Task<Fixture> Create()
        {
            var f = new Fixture(); f.Db = new(f.Options);
            f.Db.Users.AddRange(new User { Id = 10, FullName = "Chủ xe", Email = "owner@example.invalid", Status = "Active" }, new User { Id = 20, FullName = "Khách thuê", Email = "customer@example.invalid", Status = "Active" });
            f.Db.Bookings.Add(new() { Id = 77, OwnerId = 10, CustomerId = 20, VehicleId = 1, BookingCode = "BK77", Status = "Completed" });
            f.Db.Reviews.AddRange(new Review { Id = 1, BookingId = 77, ReviewerId = 20, RevieweeId = 10, VehicleId = 1, Rating = 4, Comment = "Good vehicle" }, new Review { Id = 2, BookingId = 77, ReviewerId = 10, RevieweeId = 20, Rating = 4, Comment = "Good customer" });
            await f.Db.SaveChangesAsync(); return f;
        }
        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }
    private sealed class Encryption : IEncryptionService
    {
        public string? Encrypt(string? text) => text;
        public string? Decrypt(string? text) => text;
    }
    private sealed class Notifications : INotificationService
    {
        public bool Fail { get; set; }
        public Dictionary<string, CreateNotificationRequest> Sent { get; } = [];
        public Task<NotificationResponse> CreateAsync(CreateNotificationRequest request, CancellationToken ct = default)
        {
            if (Fail) throw new InvalidOperationException("Notification offline");
            Sent.TryAdd(request.DeduplicationKey!, request); return Task.FromResult(new NotificationResponse());
        }
        public Task<PagedResult<NotificationResponse>> GetMineAsync(bool? unreadOnly, int page, int pageSize, CancellationToken ct = default, string? lang = null, string? category = null) => throw new NotSupportedException();
        public Task<NotificationUnreadCountResponse> GetUnreadCountAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<NotificationResponse> MarkAsReadAsync(long id, CancellationToken ct = default, string? lang = null) => throw new NotSupportedException();
        public Task<MarkAllNotificationsReadResponse> MarkAllAsReadAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<BroadcastNotificationResponse> BroadcastAsync(BroadcastNotificationRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    }
    private sealed class UserContext(IHttpContextAccessor accessor) : ICurrentUserContext
    { public long? UserId => long.TryParse(accessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null; }
    private sealed class Auth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var role = Request.Headers["X-Test-Role"].ToString(); if (role == "") return Task.FromResult(AuthenticateResult.NoResult());
            return Task.FromResult(AuthenticateResult.Success(new(new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.Role, role), new(ClaimTypes.NameIdentifier, Request.Headers["X-Test-User"].ToString())], "ReviewTest")), "ReviewTest")));
        }
    }
}

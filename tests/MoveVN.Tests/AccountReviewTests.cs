using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using FluentAssertions;
using FluentValidation;
using FluentValidation.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MoveVN.Api.Controllers;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Reviews.DTOs;
using MoveVN.Application.Modules.Reviews.Interfaces;
using MoveVN.Application.Modules.Reviews.Services;
using MoveVN.Application.Modules.Reviews.Validators;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;

namespace MoveVN.Tests;

public class AccountReviewTests
{
    [Fact]
    public async Task ReceivedAndWrittenAreScopedToAccountAndIncludeBothBookingRoles()
    {
        await using var fixture = await Fixture.Create();
        var received = await fixture.Service.GetMineAsync(10, new());
        received.TotalCount.Should().Be(2);
        received.Items.Select(item => item.Id).Should().Equal(4, 1);
        received.Items.Select(item => item.BookingRole).Should().Equal("Customer", "Owner");
        received.Items[1].ReviewerName.Should().Be("Customer");
        received.Items[1].RevieweeName.Should().Be("Owner");
        received.Items[1].BookingCode.Should().Be("BK77");
        received.Items[1].VehicleName.Should().Be("Honda City 2025");
        received.Items[1].Reply!.Comment.Should().Be("Thanks");
        received.Items[1].Reply!.ReplierName.Should().Be("Owner");

        var written = await fixture.Service.GetMineAsync(10, new() { Direction = "written" });
        written.Items.Select(item => item.Id).Should().Equal(5, 2);
        written.Items.Should().OnlyContain(item => item.ReviewerId == 10);
        written.Items[0].RevieweeName.Should().Be("Customer");
        written.Items[0].VehicleId.Should().Be(1, "owner reviews retain booking vehicle context");
        fixture.Db.ChangeTracker.HasChanges().Should().BeFalse();
    }

    [Fact]
    public async Task RatingAndPaginationAreAppliedInSqlWithStableNewestOrder()
    {
        await using var fixture = await Fixture.Create();
        var first = await fixture.Service.GetMineAsync(10, new() { PageSize = 1 });
        first.TotalCount.Should().Be(2);
        first.TotalPages.Should().Be(2);
        first.Items.Single().Id.Should().Be(4);
        var second = await fixture.Service.GetMineAsync(10, new() { Page = 2, PageSize = 1 });
        second.Items.Single().Id.Should().Be(1);
        var filtered = await fixture.Service.GetMineAsync(10, new() { Rating = 5 });
        filtered.TotalCount.Should().Be(1);
        filtered.Items.Single().Id.Should().Be(1);
        (await fixture.Service.GetMineAsync(999, new())).Items.Should().BeEmpty();
        (await fixture.Service.GetMineAsync(10, new() { Page = int.MaxValue })).Items.Should().BeEmpty();
    }

    [Theory]
    [InlineData("received", "owner", 1, 5)]
    [InlineData("received", "customer", 4, 3)]
    [InlineData("written", "owner", 2, 4)]
    [InlineData("written", "customer", 5, 4)]
    public async Task RoleFilterUsesTheCurrentAccountsRoleForBothDirections(string direction, string role, long expectedId, int expectedRating)
    {
        await using var fixture = await Fixture.Create();
        var result = await fixture.Service.GetMineAsync(10, new() { Direction = direction, Role = role });
        result.TotalCount.Should().Be(1);
        result.Items.Single().Id.Should().Be(expectedId);
        result.Items.Single().BookingRole.Should().Be(role == "owner" ? "Owner" : "Customer");
        result.TotalReviews.Should().Be(1);
        result.AverageRating.Should().Be(expectedRating);
        result.RatingCounts[expectedRating].Should().Be(1);
        result.RatingCounts.Values.Sum().Should().Be(1);
        var filtered = await fixture.Service.GetMineAsync(10, new() { Direction = direction, Role = role, Rating = 1 });
        filtered.Items.Should().BeEmpty();
        filtered.TotalReviews.Should().Be(1);
        filtered.AverageRating.Should().Be(expectedRating);
        filtered.RatingCounts.Should().BeEquivalentTo(result.RatingCounts);
    }

    [Fact]
    public async Task SummaryCoversEveryScopedReviewBeforeStarFilteringAndPagination()
    {
        await using var fixture = await Fixture.Create();
        fixture.Db.Bookings.AddRange(
            new Booking { Id = 81, OwnerId = 10, CustomerId = 20, VehicleId = 1, BookingCode = "BK81", Status = "Completed" },
            new Booking { Id = 82, OwnerId = 10, CustomerId = 20, VehicleId = 1, BookingCode = "BK82", Status = "Completed" });
        fixture.Db.Reviews.AddRange(
            new Review { Id = 10, BookingId = 81, ReviewerId = 20, RevieweeId = 10, VehicleId = 1, Rating = 1 },
            new Review { Id = 11, BookingId = 82, ReviewerId = 20, RevieweeId = 10, VehicleId = 1, Rating = 2 });
        await fixture.Db.SaveChangesAsync();

        var page = await fixture.Service.GetMineAsync(10, new() { Role = "owner", PageSize = 1 });
        page.Items.Should().ContainSingle();
        page.TotalReviews.Should().Be(3);
        page.AverageRating.Should().Be(2.7m);
        page.RatingCounts.Should().BeEquivalentTo(new Dictionary<int, int> { [1] = 1, [2] = 1, [3] = 0, [4] = 0, [5] = 1 });

        var filtered = await fixture.Service.GetMineAsync(10, new() { Role = "owner", Rating = 5, Page = 99, PageSize = 1 });
        filtered.TotalCount.Should().Be(1);
        filtered.Items.Should().BeEmpty();
        filtered.TotalReviews.Should().Be(page.TotalReviews);
        filtered.AverageRating.Should().Be(page.AverageRating);
        filtered.RatingCounts.Should().BeEquivalentTo(page.RatingCounts);

        var empty = await fixture.Service.GetMineAsync(999, new() { Role = "owner" });
        empty.TotalReviews.Should().Be(0);
        empty.AverageRating.Should().BeNull();
        empty.RatingCounts.Should().HaveCount(5).And.OnlyContain(pair => pair.Value == 0);
    }

    [Theory]
    [InlineData(null, 10, "", HttpStatusCode.Unauthorized)]
    [InlineData("Owner", 10, "&userId=20", HttpStatusCode.OK)]
    [InlineData("Customer", 20, "&userId=10", HttpStatusCode.OK)]
    [InlineData("Customer", 10, "&rating=6", HttpStatusCode.BadRequest)]
    [InlineData("Customer", 10, "&direction=other", HttpStatusCode.BadRequest)]
    [InlineData("Customer", 10, "&page=0", HttpStatusCode.BadRequest)]
    [InlineData("Customer", 10, "&pageSize=100", HttpStatusCode.BadRequest)]
    [InlineData("Customer", 10, "&role=admin", HttpStatusCode.BadRequest)]
    public async Task EndpointRequiresAuthenticationUsesCurrentIdAndValidatesFilters(string? role, long userId, string query, HttpStatusCode expected)
    {
        await using var fixture = await Fixture.Create();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddControllers().AddApplicationPart(typeof(ReviewsController).Assembly);
        builder.Services.AddFluentValidationAutoValidation(config => config.DisableDataAnnotationsValidation = true);
        builder.Services.AddScoped<IValidator<AccountReviewQuery>, AccountReviewQueryValidator>();
        builder.Services.AddSingleton<IReviewService>(fixture.Service);
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<ICurrentUserContext, UserContext>();
        builder.Services.AddAuthentication("AccountReviewTest").AddScheme<AuthenticationSchemeOptions, TestAuth>("AccountReviewTest", _ => { });
        builder.Services.AddAuthorization();
        await using var app = builder.Build();
        app.UseAuthentication(); app.UseAuthorization(); app.MapControllers();
        await app.StartAsync();
        using var client = app.GetTestClient();
        if (role is not null)
        {
            client.DefaultRequestHeaders.Add("X-Test-Role", role);
            client.DefaultRequestHeaders.Add("X-Test-User", userId.ToString());
        }
        var response = await client.GetAsync("/api/reviews/my?" + query.TrimStart('&'));
        response.StatusCode.Should().Be(expected);
        if (expected == HttpStatusCode.OK)
        {
            var body = await response.Content.ReadFromJsonAsync<ApiResponse<AccountReviewPageResponse>>();
            body!.Data!.Items.Should().NotBeEmpty().And.OnlyContain(item => item.RevieweeId == userId);
            body.Data.TotalReviews.Should().Be(body.Data.TotalCount);
            body.Data.RatingCounts.Values.Sum().Should().Be(body.Data.TotalReviews);
            body.Data.AverageRating.Should().NotBeNull();
        }
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly SqliteConnection _connection = new("Data Source=:memory:");
        public AppDbContext Db { get; private set; } = null!;
        public ReviewService Service => new(new BookingRepository(Db), null!, null!, NullLogger<ReviewService>.Instance);

        public static async Task<Fixture> Create()
        {
            var fixture = new Fixture();
            await fixture._connection.OpenAsync();
            fixture.Db = new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(fixture._connection).Options);
            await fixture.Db.Database.EnsureCreatedAsync();
            fixture.Db.Users.AddRange(new User { Id = 10, FullName = "Owner", Email = "owner@example.invalid" },
                new User { Id = 20, FullName = "Customer", Email = "customer@example.invalid" },
                new User { Id = 30, FullName = "Other", Email = "other@example.invalid" });
            fixture.Db.Vehicles.Add(new Vehicle { Id = 1, OwnerId = 10, Year = 2025, VehicleType = "Car",
                Brand = new VehicleBrand { Id = 1, Name = "Honda" }, Model = new VehicleModel { Id = 1, BrandId = 1, Name = "City" } });
            fixture.Db.Bookings.AddRange(
                new Booking { Id = 77, OwnerId = 10, CustomerId = 20, VehicleId = 1, BookingCode = "BK77", Status = "Completed" },
                new Booking { Id = 78, OwnerId = 20, CustomerId = 10, VehicleId = 1, BookingCode = "BK78", Status = "Completed" },
                new Booking { Id = 79, OwnerId = 30, CustomerId = 20, VehicleId = 1, BookingCode = "BK79", Status = "Completed" },
                new Booking { Id = 80, OwnerId = 10, CustomerId = 20, VehicleId = 1, BookingCode = "BK80", Status = "Cancelled" });
            var when = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
            Review Review(long id, long booking, long reviewer, long reviewee, byte rating, long? vehicle = null) => new()
            { Id = id, BookingId = booking, ReviewerId = reviewer, RevieweeId = reviewee, Rating = rating, VehicleId = vehicle, CreatedAt = when };
            fixture.Db.Reviews.AddRange(Review(1, 77, 20, 10, 5, 1), Review(2, 77, 10, 20, 4),
                Review(4, 78, 20, 10, 3), Review(5, 78, 10, 20, 4, 1),
                Review(6, 79, 20, 30, 1, 1), Review(7, 79, 99, 10, 1), Review(8, 80, 20, 10, 1, 1),
                new Review { Id = 9, BookingId = 77, ReviewerId = 20, RevieweeId = 10, Rating = 1, IsPublic = false });
            fixture.Db.ReviewReplies.Add(new ReviewReply { ReviewId = 1, ReplierId = 10, Comment = "Thanks" });
            await fixture.Db.SaveChangesAsync();
            fixture.Db.ChangeTracker.Clear();
            return fixture;
        }

        public async ValueTask DisposeAsync() { await Db.DisposeAsync(); await _connection.DisposeAsync(); }
    }

    private sealed class UserContext(IHttpContextAccessor accessor) : ICurrentUserContext
    {
        public long? UserId => long.TryParse(accessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
    }

    private sealed class TestAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var role = Request.Headers["X-Test-Role"].ToString();
            if (role == "") return Task.FromResult(AuthenticateResult.NoResult());
            return Task.FromResult(AuthenticateResult.Success(new(new ClaimsPrincipal(new ClaimsIdentity([
                new(ClaimTypes.Role, role), new(ClaimTypes.NameIdentifier, Request.Headers["X-Test-User"].ToString())], "AccountReviewTest")), "AccountReviewTest")));
        }
    }
}

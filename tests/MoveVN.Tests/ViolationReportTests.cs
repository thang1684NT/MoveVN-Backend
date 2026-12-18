using System.Text.RegularExpressions;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MoveVN.Api.Controllers;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Chats.Interfaces;
using MoveVN.Application.Modules.ViolationReports;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Documents;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public sealed class ViolationReportTests
{
    [Fact]
    public async Task Vehicle_owner_can_submit_private_evidence_and_admin_can_decide_without_republishing()
    {
        await using var fx = await Fixture.Create();
        var report = await fx.Service.CreateAsync(3, Request("Vehicle", 10), default);
        report = await fx.Change(report, 2, "Claim");
        report = await fx.Change(report, 2, "HideVehicle");
        var request = new SubmitVehicleAppealRequest(report.Version, "Chủ xe đã sửa lỗi và gửi ảnh để xác minh.", ["https://example.com/fix.png"]);
        await Assert.ThrowsAsync<ViolationException>(() => fx.Service.SubmitVehicleAppealAsync(5, 10, request, default));
        var submitted = await fx.Service.SubmitVehicleAppealAsync(4, 10, request, default);
        submitted.Appeal!.Status.Should().Be("Pending");
        (await fx.Service.GetAsync(report.Id, 3, false, default)).Appeal.Should().BeNull();
        await Assert.ThrowsAsync<ViolationException>(() => fx.Service.SubmitVehicleAppealAsync(4, 10, request, default));
        var queue = await fx.Service.ListAsync(1, true, new() { PendingAppeal = true }, default);
        queue.Items.Should().ContainSingle(x => x.Id == report.Id && x.PendingAppeal);
        var admin = await fx.Service.GetAsync(report.Id, 1, true, default);
        admin.Appeal!.EvidenceUrls.Should().Equal("https://example.com/fix.png");
        var result = await fx.Change(admin, 1, "LiftVehicleRestriction");
        result.Appeal!.Status.Should().Be("Accepted");
        var restriction = await fx.Service.GetVehicleRestrictionAsync(4, 10, default);
        restriction!.IsHeld.Should().BeFalse();
        restriction.Appeal!.Status.Should().Be("Accepted");
        (await fx.Db.Vehicles.SingleAsync()).Status.Should().Be("Hidden");
    }

    [Fact]
    public async Task Reports_a_real_counterparty_message_and_keeps_it_private_from_nonreviewers()
    {
        await using var fx = await Fixture.Create();
        const string roomId = "662a00000000000000000001";
        const string messageId = "662a00000000000000000002";
        var room = new ChatRoomDocument { Id = roomId, BookingId = "20", Participants = [new() { UserId = "3" }, new() { UserId = "4" }] };
        var message = new ChatMessageDocument { Id = messageId, RoomId = roomId, SenderId = "4", Content = "Message retained for moderation" };
        fx.Chats = DeliveryTestProxy.Create<IChatRepository>((method, args) => method.Name switch
        {
            "GetRoomByIdAsync" => Task.FromResult<ChatRoomDocument?>((string?)args![0] == roomId ? room : null),
            "GetMessageAsync" => Task.FromResult<ChatMessageDocument?>((string?)args![1] == messageId ? message : null),
            _ => throw new NotSupportedException(method.Name)
        });
        var request = new CreateChatViolationRequest(roomId, messageId, "Harassment", "Please review this message for abusive language.");
        await Assert.ThrowsAsync<ViolationException>(() => fx.Service.CreateChatAsync(5, request, default));
        await Assert.ThrowsAsync<ViolationException>(() => fx.Service.CreateChatAsync(4, request, default));

        var original = await fx.Service.CreateAsync(3, Request("Booking", 20), default);
        var report = await fx.Service.CreateChatAsync(3, request, default);
        report.Id.Should().NotBe(original.Id);
        report.ChatEvidence.Should().BeNull();
        var staff = await fx.Service.GetAsync(report.Id, 2, true, default);
        staff.ChatEvidence!.Content.Should().Be(message.Content);
        (await fx.Service.CreateChatAsync(3, request, default)).Id.Should().Be(report.Id);
        (await fx.Db.ViolationReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task Http_routes_enforce_roles_privacy_versions_and_actual_workflow()
    {
        await using var fx = await Fixture.Create();
        using var server = new TestServer(new WebHostBuilder().ConfigureServices(services =>
        {
            services.AddControllers().AddApplicationPart(typeof(ViolationReportsController).Assembly);
            services.AddAuthentication("ViolationTest").AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("ViolationTest", _ => { });
            services.AddAuthorization(); services.AddHttpContextAccessor();
            services.AddScoped<ICurrentUserContext, TestUserContext>();
            services.AddScoped<IViolationReportService>(_ => fx.Service);
        }).Configure(app => { app.UseRouting(); app.UseAuthentication(); app.UseAuthorization(); app.UseEndpoints(endpoints => endpoints.MapControllers()); }));
        using var client = server.CreateClient();
        (await client.GetAsync("/api/violation-reports/my")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        void Role(string role, string? user = null)
        {
            client.DefaultRequestHeaders.Remove("X-Test-Role"); client.DefaultRequestHeaders.Remove("X-Test-User");
            client.DefaultRequestHeaders.Add("X-Test-Role", role);
            if (user != null) client.DefaultRequestHeaders.Add("X-Test-User", user);
        }
        Role("Customer");
        (await client.GetAsync("/api/violation-reports/queue")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var response = await client.PostAsJsonAsync("/api/violation-reports", Request());
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        var id = json.GetProperty("data").GetProperty("id").GetGuid();
        var version = json.GetProperty("data").GetProperty("version").GetGuid();
        Role("Customer", "5");
        (await client.GetAsync($"/api/violation-reports/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        Role("Staff");
        (await client.PostAsJsonAsync("/api/violation-reports", Request())).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.GetAsync("/api/violation-reports/queue")).StatusCode.Should().Be(HttpStatusCode.OK);
        var claim = await client.PostAsJsonAsync($"/api/violation-reports/{id}/actions", new ChangeViolationRequest(version, "Claim", "", ""));
        claim.StatusCode.Should().Be(HttpStatusCode.OK);
        var newVersion = (await claim.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("version").GetGuid();
        (await client.PostAsJsonAsync($"/api/violation-reports/{id}/actions", new ChangeViolationRequest(version, "Reject", "", "Kết luận cũ không được áp dụng khi version đã thay đổi.")))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await client.PostAsJsonAsync($"/api/violation-reports/{id}/actions", new ChangeViolationRequest(newVersion, "Note", "PRIVATE INVESTIGATION NOTES", "")))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        Role("Customer");
        var detail = await client.GetStringAsync($"/api/violation-reports/{id}");
        detail.Should().NotContain("PRIVATE INVESTIGATION NOTES");
        JsonDocument.Parse(detail).RootElement.GetProperty("data").GetProperty("allowedActions").GetArrayLength().Should().Be(0);
    }

    private static CreateViolationRequest Request(string type = "User", long id = 4, string reason = "Fraud")
        => new(type, id, reason, "  Người dùng có dấu hiệu yêu cầu chuyển tiền ngoài nền tảng.  ", ["https://example.com/evidence.png"]);

    [Theory]
    [InlineData("User", 4)] [InlineData("Vehicle", 10)] [InlineData("Booking", 20)]
    public async Task Creates_each_target_with_snapshot_and_notifications(string type, long id)
    {
        await using var fx = await Fixture.Create();
        var report = await fx.Service.CreateAsync(3, Request(type, id), default);
        report.Status.Should().Be("Open"); report.Description.Should().NotStartWith(" ");
        report.History.Should().ContainSingle().Which.Action.Should().Be("Submitted");
        var staff = await fx.Service.GetAsync(report.Id, 2, true, default);
        staff.TargetSnapshot.Should().NotBeNullOrEmpty(); staff.AllowedActions.Should().Equal("Claim");
        (await fx.Db.Notifications.CountAsync()).Should().Be(3);
    }

    [Theory]
    [InlineData("User", 3, 3, "Fraud")]
    [InlineData("User", 2, 3, "Fraud")]
    [InlineData("Vehicle", 10, 4, "Fraud")]
    [InlineData("Booking", 20, 5, "Fraud")]
    [InlineData("Vehicle", 10, 3, "Harassment")]
    [InlineData("Invalid", 10, 3, "Fraud")]
    public async Task Rejects_self_protected_unrelated_and_invalid_targets(string type, long id, long actor, string reason)
    {
        await using var fx = await Fixture.Create();
        var action = () => fx.Service.CreateAsync(actor, Request(type, id, reason), default);
        await action.Should().ThrowAsync<ViolationException>();
        (await fx.Db.ViolationReports.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Duplicate_open_report_is_conflict_and_unique_database_constraint_exists()
    {
        await using var fx = await Fixture.Create();
        await fx.Service.CreateAsync(3, Request(), default);
        var action = () => fx.Service.CreateAsync(3, Request(), default);
        (await action.Should().ThrowAsync<ViolationException>()).Which.Status.Should().Be(409);
        fx.Db.ViolationReports.Add(new() { ReporterId = 3, TargetId = 4, TargetType = "User" });
        await fx.Db.Invoking(x => x.SaveChangesAsync()).Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task Reporter_cannot_read_other_reports_or_staff_queue_and_internal_notes_are_private()
    {
        await using var fx = await Fixture.Create(); var report = await fx.Service.CreateAsync(3, Request(), default);
        var action = () => fx.Service.GetAsync(report.Id, 5, false, default);
        (await action.Should().ThrowAsync<ViolationException>()).Which.Status.Should().Be(404);
        var queue = () => fx.Service.ListAsync(3, true, new(), default);
        (await queue.Should().ThrowAsync<ViolationException>()).Which.Status.Should().Be(403);
        var claimed = await fx.Change(report, 2, "Claim");
        await fx.Change(claimed, 2, "Note", "Chứng cứ nội bộ không được lộ cho người báo cáo.");
        var mine = await fx.Service.GetAsync(report.Id, 3, false, default);
        mine.TargetSnapshot.Should().BeNull(); mine.AssigneeName.Should().BeNull(); mine.AllowedActions.Should().BeEmpty();
        mine.History.Should().NotContain(x => x.Internal || x.Note.Contains("Chứng cứ nội bộ"));
        (await fx.Service.ListAsync(5, false, new(), default)).TotalCount.Should().Be(0);
    }

    [Fact]
    public async Task Staff_must_claim_and_cannot_suspend_but_admin_can_take_over_with_reason()
    {
        await using var fx = await Fixture.Create(); var report = await fx.Service.CreateAsync(3, Request(), default);
        var early = () => fx.Change(report, 2, "WarnUser");
        (await early.Should().ThrowAsync<ViolationException>()).Which.Status.Should().Be(409);
        report = await fx.Change(report, 2, "Claim");
        report.AllowedActions.Should().NotContain("SuspendAccount");
        var suspend = () => fx.Change(report, 2, "SuspendAccount");
        await suspend.Should().ThrowAsync<ViolationException>();
        var other = () => fx.Change(report, 7, "Claim");
        await other.Should().ThrowAsync<ViolationException>();
        var noReason = () => fx.Change(report, 1, "Takeover");
        await noReason.Should().ThrowAsync<ViolationException>();
        report = await fx.Change(report, 1, "Takeover", "Admin tiếp quản để kiểm tra vi phạm nghiêm trọng.");
        report.AssignedTo.Should().Be(1);
        report = await fx.Change(report, 1, "SuspendAccount");
        report.Status.Should().Be("Resolved"); report.Decision.Should().Be("SuspendAccount");
        fx.Tokens.Revoked.Should().Equal(4);
        (await fx.Db.Users.SingleAsync(x => x.Id == 4)).Status.Should().Be("Suspended");
        report.History.Should().Contain(x => x.Action == "AccountSuspended" && x.Internal);
    }

    [Fact]
    public async Task Stale_version_and_repeated_decision_never_apply_a_second_sanction()
    {
        await using var fx = await Fixture.Create(); var initial = await fx.Service.CreateAsync(3, Request(), default);
        var claimed = await fx.Change(initial, 2, "Claim");
        var stale = () => fx.Change(initial, 1, "Claim");
        (await stale.Should().ThrowAsync<ViolationException>()).Which.Status.Should().Be(409);
        var closed = await fx.Change(claimed, 2, "WarnUser");
        var repeat = () => fx.Change(closed, 2, "WarnUser");
        await repeat.Should().ThrowAsync<ViolationException>();
        (await fx.Db.ViolationReportEvents.CountAsync(x => x.Action == "WarnUser")).Should().Be(1);
    }

    [Fact]
    public async Task Hide_vehicle_blocks_public_listing_without_cancelling_existing_bookings_and_reopen_does_not_unhide()
    {
        await using var fx = await Fixture.Create(); var report = await fx.Service.CreateAsync(3, Request("Vehicle", 10), default);
        report = await fx.Change(report, 2, "Claim"); report = await fx.Change(report, 2, "HideVehicle");
        (await fx.Db.Vehicles.SingleAsync()).Status.Should().Be("Hidden");
        (await fx.Db.Bookings.SingleAsync()).Status.Should().Be("Confirmed");
        var notice = await fx.Db.Notifications.SingleAsync(n => n.Type == "Booking" && n.UserId == 3);
        notice.Title.Should().Be("Tạm dừng giao xe");
        notice.Body.Should().Contain("hủy miễn phí");
        notice.DataJson.Should().Contain("/customer/bookings/20");
        report = await fx.Change(report, 1, "Reopen", "Có thông tin mới cần kiểm tra lại toàn bộ sự việc.");
        report.Status.Should().Be("Open"); report.Resolution.Should().BeNull();
        (await fx.Db.Vehicles.SingleAsync()).Status.Should().Be("Hidden");
        report.History.Should().Contain(x => x.Action == "HideVehicle");
    }

    [Fact]
    public async Task Booking_report_confirms_misconduct_without_changing_money_or_booking_status()
    {
        await using var fx = await Fixture.Create(); var report = await fx.Service.CreateAsync(3, Request("Booking", 20), default);
        report = await fx.Change(report, 2, "Claim");
        report.AllowedActions.Should().NotContain(["HideVehicle", "SuspendAccount", "WarnUser"]);
        report = await fx.Change(report, 2, "ConfirmViolation");
        var booking = await fx.Db.Bookings.SingleAsync();
        booking.Status.Should().Be("Confirmed"); booking.DepositAmount.Should().Be(500000); booking.EscrowAmount.Should().Be(500000);
        report.Status.Should().Be("Resolved");
    }

    [Fact]
    public async Task Target_that_becomes_staff_cannot_be_sanctioned_and_failure_rolls_back_database_changes()
    {
        await using var fx = await Fixture.Create(); var report = await fx.Service.CreateAsync(3, Request(), default);
        report = await fx.Change(report, 1, "Claim");
        fx.Db.UserRoles.Add(new() { UserId = 4, RoleId = 2 }); await fx.Db.SaveChangesAsync();
        var action = () => fx.Change(report, 1, "SuspendAccount");
        (await action.Should().ThrowAsync<ViolationException>()).Which.Status.Should().Be(403);
        fx.Db.ChangeTracker.Clear();
        (await fx.Db.Users.SingleAsync(x => x.Id == 4)).Status.Should().Be("Active");
        (await fx.Db.ViolationReports.SingleAsync()).Status.Should().Be("InReview");
    }

    [Fact]
    public async Task Failure_to_revoke_sessions_does_not_persist_a_successful_suspension_or_resolution()
    {
        await using var fx = await Fixture.Create(); var report = await fx.Service.CreateAsync(3, Request(), default);
        report = await fx.Change(report, 1, "Claim"); fx.Tokens.Fail = true;
        var action = () => fx.Change(report, 1, "SuspendAccount");
        await action.Should().ThrowAsync<InvalidOperationException>(); fx.Db.ChangeTracker.Clear();
        (await fx.Db.Users.SingleAsync(x => x.Id == 4)).Status.Should().Be("Active");
        (await fx.Db.ViolationReports.SingleAsync()).Status.Should().Be("InReview");
        (await fx.Db.ViolationReportEvents.CountAsync(x => x.Action == "AccountSuspended")).Should().Be(0);
    }

    [Fact]
    public async Task Reject_requires_public_reason_then_new_report_is_allowed_but_reopen_conflicts()
    {
        await using var fx = await Fixture.Create(); var report = await fx.Service.CreateAsync(3, Request(), default);
        report = await fx.Change(report, 2, "Claim");
        var empty = () => fx.Service.ChangeAsync(report.Id, 2, new(report.Version, "Reject", "", ""), default);
        await empty.Should().ThrowAsync<ViolationException>();
        report = await fx.Change(report, 2, "Reject");
        await fx.Service.CreateAsync(3, Request(), default);
        var reopen = () => fx.Change(report, 1, "Reopen", "Yêu cầu xác minh lại sự việc đã kết luận trước đó.");
        (await reopen.Should().ThrowAsync<ViolationException>()).Which.Status.Should().Be(409);
    }

    [Fact]
    public async Task Officer_related_to_report_cannot_claim_even_with_admin_role()
    {
        await using var fx = await Fixture.Create(); var report = await fx.Service.CreateAsync(3, Request("Booking", 20), default);
        fx.Db.UserRoles.Add(new() { UserId = 4, RoleId = 1 }); await fx.Db.SaveChangesAsync();
        var action = () => fx.Change(report, 4, "Claim");
        (await action.Should().ThrowAsync<ViolationException>()).Which.Status.Should().Be(403);
    }

    [Theory]
    [InlineData("javascript:alert(1)")] [InlineData("http://example.com/file.png")]
    [InlineData("https://user:password@example.com/private")] [InlineData("https://127.0.0.1/a")]
    public void Unsafe_evidence_links_are_rejected(string url) =>
        ((Action)(() => ViolationRules.Evidence([url]))).Should().Throw<ViolationException>();

    [Fact]
    public async Task Only_admin_can_lift_a_violation_hold_and_lifting_does_not_publish_the_car()
    {
        await using var fx = await Fixture.Create();
        var report = await fx.Service.CreateAsync(3, Request("Vehicle", 10), default);
        report = await fx.Change(report, 2, "Claim"); report = await fx.Change(report, 2, "HideVehicle");
        (await fx.Db.Vehicles.SingleAsync()).ModerationHoldReportId.Should().Be(report.Id);
        var staffAction = () => fx.Change(report, 2, "LiftVehicleRestriction");
        await staffAction.Should().ThrowAsync<ViolationException>();
        var adminDetail = await fx.Service.GetAsync(report.Id, 1, true, default);
        adminDetail.AllowedActions.Should().Contain("LiftVehicleRestriction");
        report = await fx.Change(adminDetail, 1, "LiftVehicleRestriction");
        var vehicle = await fx.Db.Vehicles.SingleAsync();
        vehicle.ModerationHoldReportId.Should().BeNull(); vehicle.Status.Should().Be("Hidden");
        report.Status.Should().Be("Resolved"); report.Decision.Should().Be("HideVehicle");
        report.History.Should().Contain(x => x.Action == "LiftVehicleRestriction");
    }

    [Theory]
    [InlineData("Suspended")] [InlineData("Deleted")] [InlineData("Pending")]
    public async Task Account_status_blocks_an_old_authenticated_principal(string status)
    {
        await using var fx = await Fixture.Create();
        var principal = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
            [new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, "4")], "existing-jwt"));
        (await ActiveAccountGuard.IsActiveAsync(principal, fx.Db, default)).Should().BeTrue();
        var user = await fx.Db.Users.SingleAsync(x => x.Id == 4); user.Status = status;
        await fx.Db.SaveChangesAsync();
        (await ActiveAccountGuard.IsActiveAsync(principal, fx.Db, default)).Should().BeFalse();
    }

    [Fact]
    public async Task Missing_or_invalid_account_principal_cannot_pass_the_guard()
    {
        await using var fx = await Fixture.Create();
        (await ActiveAccountGuard.IsActiveAsync(null, fx.Db, default)).Should().BeFalse();
        var principal = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
            [new System.Security.Claims.Claim("sub", "9999")], "existing-jwt"));
        (await ActiveAccountGuard.IsActiveAsync(principal, fx.Db, default)).Should().BeFalse();
    }

    [Fact]
    public async Task A_hold_blocks_booking_even_if_a_stale_vehicle_has_approved_status()
    {
        await using var fx = await Fixture.Create();
        var vehicle = await fx.Db.Vehicles.SingleAsync(); vehicle.ModerationHoldReportId = Guid.NewGuid();
        vehicle.Status = "Approved";
        ((Action)(() => ViolationVehicleGuard.EnsureCanPublishOrBook(vehicle)))
            .Should().Throw<MoveVN.Application.Common.Exceptions.ValidationException>();
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly SqliteConnection connection = new("Data Source=:memory:");
        public AppDbContext Db { get; private set; } = null!;
        public FakeTokens Tokens { get; } = new();
        public IChatRepository? Chats { get; set; }
        public ViolationReportService Service => new(Db, Tokens, new FakeImages(), chats: Chats);
        public async Task<ViolationDetail> Change(ViolationDetail d, long actor, string action, string note = "")
            => await Service.ChangeAsync(d.Id, actor, new(d.Version, action, note, "Đã kiểm tra thông tin và xác minh căn cứ xử lý sự việc này."), default);
        public static async Task<Fixture> Create()
        {
            var fx = new Fixture(); await fx.connection.OpenAsync();
            fx.Db = new TestContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(fx.connection).Options);
            await fx.Db.Database.EnsureCreatedAsync();
            fx.Db.Users.AddRange(Enumerable.Range(1, 7).Select(id => new User { Id = id, FullName = "User " + id, Status = "Active" }));
            fx.Db.Roles.AddRange(new Role { Id = 1, Name = "Admin" }, new Role { Id = 2, Name = "Staff" }, new Role { Id = 3, Name = "Customer" }, new Role { Id = 4, Name = "Owner" });
            fx.Db.UserRoles.AddRange(new UserRole { UserId = 1, RoleId = 1 }, new UserRole { UserId = 2, RoleId = 2 }, new UserRole { UserId = 3, RoleId = 3 }, new UserRole { UserId = 4, RoleId = 4 }, new UserRole { UserId = 5, RoleId = 3 }, new UserRole { UserId = 7, RoleId = 2 });
            fx.Db.Vehicles.Add(new() { Id = 10, OwnerId = 4, LicensePlate = "43A-12345", Status = "Approved" });
            fx.Db.Bookings.Add(new() { Id = 20, BookingCode = "BK-TEST-20", OwnerId = 4, CustomerId = 3, VehicleId = 10, Status = "Confirmed", DepositAmount = 500000, EscrowAmount = 500000 });
            await fx.Db.SaveChangesAsync(); fx.Db.ChangeTracker.Clear(); return fx;
        }
        public async ValueTask DisposeAsync() { await Db.DisposeAsync(); await connection.DisposeAsync(); }
    }
    private sealed class TestContext(DbContextOptions<AppDbContext> options) : AppDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            Type[] allowed = [typeof(User), typeof(Role), typeof(UserRole), typeof(Vehicle), typeof(Booking), typeof(Notification), typeof(ViolationReport), typeof(ViolationReportEvent)];
            foreach (var e in builder.Model.GetEntityTypes().ToArray()) if (!allowed.Contains(e.ClrType)) builder.Ignore(e.ClrType);
            builder.Entity<Vehicle>().Ignore(x => x.Brand).Ignore(x => x.Model).Ignore(x => x.Variant).Ignore(x => x.Area)
                .Ignore(x => x.Owner).Ignore(x => x.Pricing).Ignore(x => x.FeatureMappings).Ignore(x => x.SurchargePolicies);
            builder.Entity<Booking>().Ignore(x => x.PricingDetails);
            ViolationReportConfiguration.Configure(builder);
            foreach (var e in builder.Model.GetEntityTypes()) foreach (var p in e.GetProperties())
                p.SetColumnName(Regex.Replace(p.Name, "(?<!^)([A-Z])", "_$1").ToLowerInvariant());
        }
    }
    private sealed class TestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var role = Request.Headers["X-Test-Role"].ToString();
            if (role == "") return Task.FromResult(AuthenticateResult.NoResult());
            var id = Request.Headers["X-Test-User"].FirstOrDefault() ?? (role == "Admin" ? "1" : role == "Staff" ? "2" : "3");
            var identity = new ClaimsIdentity([new(ClaimTypes.NameIdentifier, id), new(ClaimTypes.Role, role)], "ViolationTest");
            return Task.FromResult(AuthenticateResult.Success(new(new ClaimsPrincipal(identity), "ViolationTest")));
        }
    }
    private sealed class TestUserContext(Microsoft.AspNetCore.Http.IHttpContextAccessor context) : ICurrentUserContext
    {
        public long? UserId => long.TryParse(context.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
    }

    private sealed class FakeTokens : IRefreshTokenService
    {
        public List<long> Revoked { get; } = []; public bool Fail { get; set; }
        public Task RevokeAllByUserIdAsync(long userId, CancellationToken ct = default)
        { if (Fail) throw new InvalidOperationException("Token service unavailable"); Revoked.Add(userId); return Task.CompletedTask; }
        public Task<(string PlainToken, RefreshToken Entity)> CreateAsync(long id, string? device, string session, string? ip, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<RefreshToken> ValidateAsync(string token, CancellationToken ct = default) => throw new NotSupportedException();
        public Task RevokeAsync(string token, CancellationToken ct = default) => throw new NotSupportedException();
    }
    private sealed class FakeImages : ICloudinaryService
    {
        public Task<CloudinaryUploadResult> UploadAsync(Stream stream, string file, string folder, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<CloudinaryUploadResult> UploadWithPublicIdAsync(Stream stream, string file, string id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string> GetSignedUrlAsync(string id, int expiryMinutes = 60) => throw new NotSupportedException();
        public Task DeleteAsync(string id, CancellationToken ct = default) => throw new NotSupportedException();
    }
}

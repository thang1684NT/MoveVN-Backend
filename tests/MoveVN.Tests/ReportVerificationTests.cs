using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MoveVN.Api.Controllers;
using MoveVN.Application.Modules.Reporting.DTOs;
using MoveVN.Application.Modules.Reporting.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class ReportVerificationTests
{
    private static readonly ReportPeriod Period = new(new(2026, 9, 1), new(2026, 9, 2), "day");
    private static AppDbContext Context() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private static OtpCode Code(long id, string purpose, DateTime created, bool used = false, DateTime? usedAt = null, byte attempts = 0)
        => new() { Id = id, Purpose = purpose, CreatedAt = created, IsUsed = used, UsedAt = usedAt, Attempts = attempts,
            Email = "private@test.local", OtpCodeHash = "PRIVATE_HASH", ExpiresAt = created.AddMinutes(10) };

    [Fact]
    public async Task OtpIncludesAllPurposesAnonymousRegistrationsAndSeparatesIssueAndConfirmationPeriods()
    {
        await using var db = Context();
        db.OtpCodes.AddRange(
            Code(1, "Register", Period.StartUtc, true, Period.StartUtc, 2),
            Code(2, "ContractView", Period.StartUtc.AddTicks(-1), true, Period.StartUtc.AddHours(1)),
            Code(3, "ContractSign", Period.StartUtc, true, Period.EndUtc, 1),
            Code(4, "SetupPin", Period.EndUtc.AddTicks(-1), attempts: 3),
            Code(5, "ForgotPin", Period.EndUtc, true, Period.EndUtc),
            Code(6, "VerifyEmail", Period.StartUtc, true),
            Code(7, "BankAccountUpdate", Period.StartUtc),
            Code(8, "FuturePurpose", Period.StartUtc.AddDays(1), true, Period.StartUtc.AddDays(1)),
            Code(9, "ForgotPassword", Period.StartUtc, false, Period.StartUtc),
            Code(10, "Register", Period.StartUtc.AddTicks(-1), true, Period.StartUtc.AddTicks(-1)));
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var report = await new ReportVerificationService(db).ReadAsync(Period);
        report.Otp.Created.Should().Be(7); report.Otp.Used.Should().Be(4); report.Otp.Unused.Should().Be(3);
        report.Otp.FailedAttempts.Should().Be(6); report.Otp.SuccessfulInPeriod.Should().Be(3);
        report.Otp.UsedWithoutTimestamp.Should().Be(1);
        report.Otp.Purposes.Single(x => x.Purpose == "ContractView").Should().Be(new OtpPurposeReport("ContractView", 0, 0, 0, 0, 1));
        report.Otp.Purposes.Single(x => x.Purpose == "ContractSign").SuccessfulInPeriod.Should().Be(0);
        report.Otp.Purposes.Single(x => x.Purpose == "FuturePurpose").SuccessfulInPeriod.Should().Be(1);
        JsonSerializer.Serialize(report).Should().NotContain("private@test.local").And.NotContain("PRIVATE_HASH");
        db.ChangeTracker.Entries().Should().BeEmpty();
    }

    [Fact]
    public async Task NationalIdIncludesAutomaticAndStaffDecisionsWithoutInventingMissingDatesOrCountingLicenses()
    {
        await using var db = Context();
        VerificationRequest Request(long id, string status, DateTime? created = null, DateTime? processed = null, DateTime? reviewed = null,
            long userId = 42, string type = "NationalId")
            => new() { Id = id, UserId = userId, Type = type, Status = status, CreatedAt = created ?? Period.StartUtc,
                ProcessedAt = processed, ReviewedAt = reviewed, ReviewedBy = reviewed.HasValue ? 99 : null };
        db.VerificationRequests.AddRange(
            Request(1, "Verified", processed: Period.StartUtc),
            Request(2, "Verified", Period.StartUtc.AddTicks(-1), Period.StartUtc.AddDays(-1), Period.StartUtc),
            Request(3, "Verified", processed: Period.StartUtc, reviewed: Period.EndUtc),
            Request(4, "Verified"), Request(5, "Pending"), Request(6, "NeedMoreInfo"), Request(7, "Rejected"),
            Request(8, "Failed", Period.EndUtc.AddTicks(-1), userId: 43),
            Request(9, "Processing"), Request(10, "FutureStatus"),
            Request(11, "Verified", processed: Period.StartUtc, type: "DriverLicense"),
            Request(12, "Verified", Period.EndUtc, Period.EndUtc),
            Request(13, "Verified", Period.StartUtc.AddTicks(-1), Period.StartUtc.AddTicks(-1)),
            Request(14, "Verified", processed: Period.EndUtc));
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var report = await new ReportVerificationService(db).ReadAsync(Period);
        report.NationalId.Submitted.Should().Be(10); report.NationalId.Applicants.Should().Be(2);
        report.NationalId.VerifiedInPeriod.Should().Be(2); report.NationalId.VerifiedWithoutTimestamp.Should().Be(1);
        report.NationalId.Statuses.Single(x => x.Status == "Verified").Should().Be(new NationalIdStatusReport("Verified", 4, 40));
        report.NationalId.Statuses.Single(x => x.Status == "FutureStatus").Count.Should().Be(1);
        report.NationalId.Statuses.Sum(x => x.Count).Should().Be(10);
        db.ChangeTracker.Entries().Should().BeEmpty();
    }

    [Fact]
    public async Task EmptyAndRegroupedPeriodsReturnStableZeroCountsWithoutMongo()
    {
        await using var db = Context();
        foreach (var mode in new[] { "day", "week", "month" })
        {
            var report = await new ReportVerificationService(db).ReadAsync(Period with { Granularity = mode });
            report.Otp.Created.Should().Be(0); report.Otp.SuccessfulInPeriod.Should().Be(0);
            report.Otp.Purposes.Should().HaveCount(8).And.OnlyContain(x => x.Created == 0 && x.FailedAttempts == 0);
            report.NationalId.Statuses.Should().HaveCount(6).And.OnlyContain(x => x.Count == 0 && x.Percentage == 0);
        }
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("Customer", HttpStatusCode.Forbidden)]
    [InlineData("Owner", HttpStatusCode.Forbidden)]
    [InlineData("Admin", HttpStatusCode.OK)]
    [InlineData("Staff", HttpStatusCode.OK)]
    public async Task EndpointEnforcesAdminAndStaffRoles(string? role, HttpStatusCode expected)
    {
        var service = new StubVerificationService();
        using var server = Server(service); using var client = server.CreateClient();
        if (role is not null) client.DefaultRequestHeaders.Add("X-Test-Role", role);
        var response = await client.GetAsync("/api/reports/statistics/verification?fromDate=2026-09-01&toDate=2026-09-02");
        response.StatusCode.Should().Be(expected);
        service.Calls.Should().Be(expected == HttpStatusCode.OK ? 1 : 0);
        if (expected == HttpStatusCode.OK) (await response.Content.ReadAsStringAsync()).Should().Contain("successfulInPeriod").And.Contain("nationalId");
    }

    [Fact]
    public async Task InvalidDateFilterNeverCallsService()
    {
        var service = new StubVerificationService();
        using var server = Server(service); using var client = server.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Role", "Staff");
        var response = await client.GetAsync("/api/reports/statistics/verification?fromDate=2026-09-03&toDate=2026-09-01");
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest); service.Calls.Should().Be(0);
    }

    private static TestServer Server(StubVerificationService service) => new(new WebHostBuilder().ConfigureServices(services =>
    {
        services.AddControllers().AddApplicationPart(typeof(ReportVerificationController).Assembly);
        services.AddSingleton<IReportVerificationService>(service);
        services.AddAuthentication("ReportTest").AddScheme<AuthenticationSchemeOptions, ReportTestAuthentication>("ReportTest", _ => { });
        services.AddAuthorization();
    }).Configure(app => { app.UseRouting(); app.UseAuthentication(); app.UseAuthorization(); app.UseEndpoints(endpoints => endpoints.MapControllers()); }));

    private sealed class StubVerificationService : IReportVerificationService
    {
        public int Calls { get; private set; }
        public Task<VerificationExplorerReport> ReadAsync(ReportPeriod period, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult(new VerificationExplorerReport(DateTime.UtcNow,
                new(0, 0, 0, 0, 0, 0, []), new(0, 0, 0, 0, [])));
        }
    }

    public sealed class ReportTestAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var role = Request.Headers["X-Test-Role"].ToString();
            if (string.IsNullOrEmpty(role)) return Task.FromResult(AuthenticateResult.NoResult());
            var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "1"), new Claim(ClaimTypes.Role, role)], Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }
}

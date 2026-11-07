using System.Reflection;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Api.Services;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.Contracts.Interfaces;
using MoveVN.Application.Modules.Disputes.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Application.Modules.SupportTickets.DTOs;
using MoveVN.Application.Modules.SupportTickets.Interfaces;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;
using MoveVN.Infrastructure.Persistence.Repositories.Disputes;

namespace MoveVN.Tests;

public partial class BookingWalletServiceTests
{
    public class ConfigProxy : DispatchProxy
    {
        public Func<MethodInfo, object?[]?, object?> Handler { get; set; } = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => Handler(method!, args);
    }

    private static ISystemConfigService CreateConfig(Func<MethodInfo, object?> handler)
        => CreateConfig((m, _) => handler(m));

    private static ISystemConfigService CreateConfig(Func<MethodInfo, object?[]?, object?> handler)
    {
        var config = DispatchProxy.Create<ISystemConfigService, ConfigProxy>();
        ((ConfigProxy)config).Handler = handler;
        return config;
    }

    private static ServiceProvider CreateAutoCancelProvider(
        AppDbContext db,
        IBookingWalletService wallet,
        ISystemConfigService config,
        INotificationService? notifications = null,
        ISupportTicketService? support = null)
    {
        var contracts = DispatchProxy.Create<IContractService, CheckoutProxy>();
        ((CheckoutProxy)contracts).Handler = (m, _) => m.Name switch
        {
            nameof(IContractService.CancelLiveForBookingAsync) => Task.CompletedTask,
            // Không có gia hạn chờ ký trong các kịch bản job nền.
            nameof(IContractService.CancelPendingExtensionForBookingAsync) => Task.FromResult(false),
            _ => throw new NotSupportedException(m.Name),
        };
        return new ServiceCollection()
            .AddSingleton<IBookingRepository>(new BookingRepository(db))
            .AddSingleton<IBookingWalletService>(wallet)
            .AddSingleton<IDisputeRepository>(new DisputeRepository(db))
            .AddSingleton<IAuditLogRepository>(new AuditLogRepository(db))
            .AddSingleton<IRedisLockService>(new FakeSettleLockService())
            .AddSingleton(contracts)
            .AddSingleton(notifications ?? DispatchProxy.Create<INotificationService, CheckoutReminderTests.NotificationProxy>())
            .AddSingleton(support ?? DispatchProxy.Create<ISupportTicketService, ConfigProxy>())
            .AddSingleton(config)
            .BuildServiceProvider();
    }

    private static BookingAutoCancelJob CreateJob(IServiceProvider provider)
        => new(new ConfigurationBuilder().Build(),
            NullLogger<BookingAutoCancelJob>.Instance,
            provider.GetRequiredService<IServiceScopeFactory>());

    private static async Task SeedLateReturnScenarioAsync(
        AppDbContext db,
        DateTime nextStartDate,
        bool previousHasCheckOut = false,
        DateTime? actualReturnAt = null)
    {
        // Chuyến trước: đang giữ xe quá hạn (khách A chưa trả).
        db.Bookings.Add(new Booking
        {
            Id = 901, BookingCode = "BK-PREV", VehicleId = 71, CustomerId = 700, OwnerId = 702,
            Status = "InProgress",
            StartDate = nextStartDate.AddDays(-2), EndDate = nextStartDate.AddHours(-1),
            CreatedAt = nextStartDate.AddDays(-3), UpdatedAt = nextStartDate.AddDays(-3),
        });
        // Chuyến sau: khách B chờ nhận xe.
        db.Bookings.Add(new Booking
        {
            Id = 902, BookingCode = "BK-NEXT", VehicleId = 71, CustomerId = 701, OwnerId = 702,
            Status = "DepositPaid",
            StartDate = nextStartDate, EndDate = nextStartDate.AddDays(2),
            TotalAmount = 2_400_000m,
            CreatedAt = nextStartDate.AddDays(-5), UpdatedAt = nextStartDate.AddDays(-5),
        });
        if (previousHasCheckOut)
        {
            db.InspectionReports.Add(new InspectionReport
            {
                BookingId = 901, Type = "CheckOut",
                ActualReturnAt = actualReturnAt ?? nextStartDate.AddHours(3),
                CreatedAt = nextStartDate,
            });
        }
        await db.SaveChangesAsync();
    }

    private static async Task<Booking> SeedJobScenarioAsync(AppDbContext db, DateTime startDate, bool previousHasCheckOut)
    {
        var next = await SeedDepositPaidBookingAsync(db, startDate);
        db.Bookings.Add(new Booking
        {
            Id = 901, BookingCode = "BK-PREV", VehicleId = 71, CustomerId = 700, OwnerId = OwnerId,
            Status = "InProgress",
            StartDate = startDate.AddDays(-2), EndDate = startDate.AddHours(-1),
            CreatedAt = startDate.AddDays(-3), UpdatedAt = startDate.AddDays(-3),
        });
        if (previousHasCheckOut)
        {
            db.InspectionReports.Add(new InspectionReport
            {
                BookingId = 901, Type = "CheckOut",
                ActualReturnAt = startDate.AddHours(3),
                CreatedAt = startDate,
            });
        }
        next.VehicleId = 71;
        next.LatePickupAcceptedAt = DateTime.UtcNow.AddHours(-3);
        await db.SaveChangesAsync();
        return next;
    }

    [Fact]
    public async Task AcceptWait_KeepsOverdueBookingAlive_WhileVehicleStillHeldByPrevious()
    {
        var (wallet, db) = CreateService(Guid.NewGuid().ToString());
        var next = await SeedJobScenarioAsync(db, DateTime.UtcNow.AddHours(-25), previousHasCheckOut: false);

        var config = CreateConfig(m => m.Name == nameof(ISystemConfigService.GetIntAsync)
            ? Task.FromResult(24) : throw new NotSupportedException(m.Name));
        using var provider = CreateAutoCancelProvider(db, wallet, config);
        await CreateJob(provider).AutoCancelOverdueBookingsAsync(provider, config, default);

        db.ChangeTracker.Clear();
        var result = await db.Bookings.SingleAsync(b => b.Id == next.Id);
        result.Status.Should().Be("DepositPaid");
        result.CancellationSource.Should().BeNull();
        (await db.Wallets.SingleAsync(w => w.UserId == CustomerId)).Balance.Should().Be(100_000m);
    }

    [Fact]
    public async Task AcceptWait_OnceVehicleReturnedLate_CancelsWithFullRefundAndLateReturnSource()
    {
        var (wallet, db) = CreateService(Guid.NewGuid().ToString());
        var next = await SeedJobScenarioAsync(db, DateTime.UtcNow.AddHours(-25), previousHasCheckOut: true);

        var config = CreateConfig(m => m.Name == nameof(ISystemConfigService.GetIntAsync)
            ? Task.FromResult(24) : throw new NotSupportedException(m.Name));
        using var provider = CreateAutoCancelProvider(db, wallet, config);
        await CreateJob(provider).AutoCancelOverdueBookingsAsync(provider, config, default);

        db.ChangeTracker.Clear();
        var result = await db.Bookings.SingleAsync(b => b.Id == next.Id);
        result.Status.Should().Be("Cancelled");
        result.CancellationSource.Should().Be("PreviousBookingLateReturn");
        result.CancellationRefundAmount.Should().Be(500_000m);
        result.CancellationForfeitedAmount.Should().Be(0m);
        (await db.Wallets.SingleAsync(w => w.UserId == CustomerId)).Balance.Should().Be(600_000m);
    }

    [Fact]
    public async Task ApplyLatePickupHours_ExtendsEndDateByDelayHours_WithValueFromLateFee()
    {
        var db = CreateContext(Guid.NewGuid().ToString());
        var now = DateTime.UtcNow;
        var start = now.AddMinutes(-90);
        await SeedLateReturnScenarioAsync(db, start);
        var next = await db.Bookings.SingleAsync(b => b.Id == 902);
        next.LatePickupAcceptedAt = now.AddMinutes(-120);
        db.BookingSurcharges.Add(new BookingSurcharge
        {
            BookingId = 901, BookingSurchargeTermId = 1, FeeType = "LateReturn",
            Status = "PendingConfirmation", Amount = 200_000m,
        });
        await db.SaveChangesAsync();
        var previous = await db.Bookings.SingleAsync(b => b.Id == 901);
        var repo = new BookingRepository(db);
        var originalEndDate = next.EndDate;

        var config = CreateConfig(m => m.Name == nameof(ISystemConfigService.GetIntAsync)
            ? Task.FromResult(10) : throw new NotSupportedException(m.Name));
        var result = await LateReturnCompensation.ApplyLatePickupHoursAsync(repo, config, previous, now.AddMinutes(30), default);

        result.Should().NotBeNull();
        // Trả muộn 2h → readyAt = trả + 60 phút = muộn 3 giờ so với giờ nhận của B.
        result!.Hours.Should().Be(3m);
        result.LateFee.Should().Be(200_000m);
        // 2_400_000đ / 48h = 50_000đ/h → bù 3 giờ = 150_000đ.
        result.Amount.Should().Be(150_000m);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var reloaded = await db.Bookings.AsNoTracking().SingleAsync(b => b.Id == 902);
        reloaded.EndDate.Should().Be(originalEndDate.AddHours(3));
        reloaded.LatePickupCompensationHours.Should().Be(3m);
        reloaded.LatePickupCompensationAmount.Should().Be(150_000m);
        reloaded.LatePickupCompensatedAt.Should().NotBeNull();
        (await db.BookingStatusHistory.CountAsync(h => h.BookingId == 902 && h.Note.Contains("Bù giờ"))).Should().Be(1);
    }

    [Fact]
    public async Task ApplyLatePickupHours_CapsExtensionAtNextCommittedBooking()
    {
        var db = CreateContext(Guid.NewGuid().ToString());
        var now = DateTime.UtcNow;
        var start = now.AddMinutes(-90);
        await SeedLateReturnScenarioAsync(db, start);
        var next = await db.Bookings.SingleAsync(b => b.Id == 902);
        next.LatePickupAcceptedAt = now.AddMinutes(-120);
        // Chuyến kế tiếp của cùng xe: chỉ còn 2 giờ trống sau EndDate của B (kể cả 60 phút chuẩn bị).
        db.Bookings.Add(new Booking
        {
            Id = 903, BookingCode = "BK-FOLLOW", VehicleId = 71, CustomerId = 703, OwnerId = 702,
            Status = "DepositPaid",
            StartDate = next.EndDate.AddHours(3), EndDate = next.EndDate.AddHours(30),
        });
        await db.SaveChangesAsync();
        var previous = await db.Bookings.SingleAsync(b => b.Id == 901);
        var repo = new BookingRepository(db);
        var originalEndDate = next.EndDate;

        var config = CreateConfig(m => m.Name == nameof(ISystemConfigService.GetIntAsync)
            ? Task.FromResult(10) : throw new NotSupportedException(m.Name));
        var result = await LateReturnCompensation.ApplyLatePickupHoursAsync(repo, config, previous, now.AddMinutes(30), default);

        result.Should().NotBeNull();
        result!.Hours.Should().Be(2m); // Giới hạn bởi chuyến kế tiếp, không phải 3h trễ.
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var reloaded = await db.Bookings.AsNoTracking().SingleAsync(b => b.Id == 902);
        reloaded.EndDate.Should().Be(originalEndDate.AddHours(2));
        // Không bao giờ đè lên khoảng chuẩn bị 60 phút của chuyến sau.
        reloaded.EndDate.Should().BeOnOrBefore((await db.Bookings.AsNoTracking().SingleAsync(b => b.Id == 903))
            .StartDate.AddMinutes(-RentalAvailabilityRules.TurnaroundMinutes));
    }

    [Fact]
    public async Task ApplyLatePickupHours_SkipsBookingWithoutAcceptance()
    {
        var db = CreateContext(Guid.NewGuid().ToString());
        var now = DateTime.UtcNow;
        await SeedLateReturnScenarioAsync(db, now.AddMinutes(-90));
        var next = await db.Bookings.SingleAsync(b => b.Id == 902);
        var originalEndDate = next.EndDate;
        var previous = await db.Bookings.SingleAsync(b => b.Id == 901);

        var config = CreateConfig(m => m.Name == nameof(ISystemConfigService.GetIntAsync)
            ? Task.FromResult(10) : throw new NotSupportedException(m.Name));
        var result = await LateReturnCompensation.ApplyLatePickupHoursAsync(
            new BookingRepository(db), config, previous, now.AddMinutes(90), default);

        result.Should().BeNull();
        db.ChangeTracker.Clear();
        (await db.Bookings.AsNoTracking().SingleAsync(b => b.Id == 902)).EndDate.Should().Be(originalEndDate);
    }

    [Fact]
    public async Task TryIssueRebookVoucher_CreatesSharedSplitVoucher_ExactlyOnce()
    {
        var db = CreateContext(Guid.NewGuid().ToString());
        var now = DateTime.UtcNow;
        var booking = new Booking
        {
            Id = 950, BookingCode = "BK-2026-0001", VehicleId = 71,
            CustomerId = CustomerId, OwnerId = OwnerId,
            Status = "Cancelled", CancellationSource = "PreviousBookingLateReturn",
            StartDate = now.AddHours(-3), EndDate = now.AddDays(2),
            TotalAmount = 1_000_000m,
        };
        db.Bookings.Add(booking);
        await db.SaveChangesAsync();

        var promoRepo = new PromotionRepository(db);
        var config = CreateConfig((m, _) => m.Name switch
        {
            nameof(ISystemConfigService.GetDecimalAsync) => Task.FromResult(30m),
            nameof(ISystemConfigService.GetIntAsync) => Task.FromResult(30),
            nameof(ISystemConfigService.GetBoolAsync) => Task.FromResult(false),
            _ => throw new NotSupportedException(m.Name),
        });
        var notifications = DispatchProxy.Create<INotificationService, CheckoutReminderTests.NotificationProxy>();
        var logger = NullLogger<BookingWalletServiceTests>.Instance;

        await LateReturnCompensation.TryIssueRebookVoucherAsync(promoRepo, config, notifications, logger, booking, now, default);
        await LateReturnCompensation.TryIssueRebookVoucherAsync(promoRepo, config, notifications, logger, booking, now, default);

        db.ChangeTracker.Clear();
        var vouchers = await db.Promotions.AsNoTracking().ToListAsync();
        vouchers.Should().ContainSingle();
        var voucher = vouchers.Single();
        voucher.Code.Should().Be("LRTN-BK-2026-0001");
        voucher.WhoBears.Should().Be("Shared");
        voucher.OwnerBearsPercent.Should().Be(50m);
        voucher.OwnerId.Should().Be(OwnerId);
        voucher.DiscountType.Should().Be("Fixed");
        voucher.MaxUsageCount.Should().Be(1);
        voucher.ApprovalStatus.Should().Be("Approved");
        voucher.IsActive.Should().BeTrue();
        voucher.MaxDiscountAmount.Should().Be(voucher.DiscountValue);
        // 3 giờ trễ × ~19.608đ/h ≈ 58.824đ; luôn trong khoảng tối thiểu 10.000đ và trần 30% (300.000đ).
        voucher.DiscountValue.Should().BeInRange(10_000m, 300_000m);
        voucher.DiscountValue.Should().BeGreaterThan(10_000m);
        var request = ((CheckoutReminderTests.NotificationProxy)notifications).Requests.Should().ContainSingle().Subject;
        request.DeduplicationKey.Should().Be($"booking:{booking.Id}:late-return-voucher:{CustomerId}");
        request.UserId.Should().Be(CustomerId);
    }

    [Fact]
    public async Task TryIssueRebookVoucher_SurvivesConfigFailure_WithoutBreakingCancellation()
    {
        var db = CreateContext(Guid.NewGuid().ToString());
        var booking = new Booking
        {
            Id = 951, BookingCode = "BK-2026-0002", VehicleId = 71,
            CustomerId = CustomerId, OwnerId = OwnerId,
            Status = "Cancelled", CancellationSource = "PreviousBookingLateReturn",
            StartDate = DateTime.UtcNow.AddHours(-3), EndDate = DateTime.UtcNow.AddDays(2),
            TotalAmount = 1_000_000m,
        };
        db.Bookings.Add(booking);
        await db.SaveChangesAsync();

        var config = CreateConfig((m, _) => throw new NotSupportedException(m.Name));
        var notifications = DispatchProxy.Create<INotificationService, CheckoutReminderTests.NotificationProxy>();

        await LateReturnCompensation.TryIssueRebookVoucherAsync(
            new PromotionRepository(db), config, notifications, NullLogger<BookingWalletServiceTests>.Instance, booking, DateTime.UtcNow, default);

        // Không ném exception — luồng hủy booking không bao giờ bị hỏng vì voucher.
        db.ChangeTracker.Clear();
        (await db.Promotions.AsNoTracking().CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task IsVehicleStillHeldByPrevious_TrueUntilCheckOutReportExists()
    {
        var db = CreateContext(Guid.NewGuid().ToString());
        var now = DateTime.UtcNow;
        await SeedLateReturnScenarioAsync(db, now.AddHours(-1));
        var next = await db.Bookings.SingleAsync(b => b.Id == 902);
        var repo = new BookingRepository(db);

        (await BookingReturnRules.IsVehicleStillHeldByPreviousAsync(repo, next, default)).Should().BeTrue();

        db.InspectionReports.Add(new InspectionReport
        {
            BookingId = 901, Type = "CheckOut", ActualReturnAt = now, CreatedAt = now,
        });
        await db.SaveChangesAsync();

        (await BookingReturnRules.IsVehicleStillHeldByPreviousAsync(repo, next, default)).Should().BeFalse();
    }

    [Fact]
    public async Task NotifyLateReturnRisk_WarnsCustomersAndOwners_WithStableDedupeKeys()
    {
        var db = CreateContext(Guid.NewGuid().ToString());
        var now = DateTime.UtcNow;
        // Chuyến trước đã quá hạn trả (EndDate = giờ nhận - 1h < now) trong khi chuyến B sắp bắt đầu.
        await SeedLateReturnScenarioAsync(db, now.AddMinutes(30));
        var config = CreateConfig(m => m.Name == nameof(ISystemConfigService.GetIntAsync)
            ? Task.FromResult(24) : throw new NotSupportedException(m.Name));
        var notifications = DispatchProxy.Create<INotificationService, CheckoutReminderTests.NotificationProxy>();
        using var provider = new ServiceCollection()
            .AddSingleton<IBookingRepository>(new BookingRepository(db))
            .AddSingleton(notifications)
            .BuildServiceProvider();
        var job = CreateJob(provider);

        await job.NotifyLateReturnRiskAsync(provider, config, default);

        var requests = ((CheckoutReminderTests.NotificationProxy)notifications).Requests;
        // 2 cảnh báo rủi ro cho chuyến B + 2 nhắc trả xe cho chính chuyến quá hạn (khách + chủ xe).
        requests.Should().HaveCount(4);
        requests.Select(r => r.UserId).Should().BeEquivalentTo(new long[] { 700, 701, 702, 702 });
        requests.Select(r => r.DeduplicationKey).Should().BeEquivalentTo(new[]
        {
            "booking:902:late-return-risk:701",
            "booking:902:late-return-risk:702",
            "booking:901:late-return-reminder:700",
            "booking:901:late-return-reminder:702",
        });
    }

    [Fact]
    public async Task NotifyLateReturnRisk_StaysSilent_WhenPreviousTripReturnedOnTime()
    {
        var db = CreateContext(Guid.NewGuid().ToString());
        var now = DateTime.UtcNow;
        await SeedLateReturnScenarioAsync(db, now.AddHours(2), previousHasCheckOut: true, actualReturnAt: now.AddHours(-2));
        var config = CreateConfig(m => m.Name == nameof(ISystemConfigService.GetIntAsync)
            ? Task.FromResult(24) : throw new NotSupportedException(m.Name));
        var notifications = DispatchProxy.Create<INotificationService, CheckoutReminderTests.NotificationProxy>();
        using var provider = new ServiceCollection()
            .AddSingleton<IBookingRepository>(new BookingRepository(db))
            .AddSingleton(notifications)
            .BuildServiceProvider();
        var job = CreateJob(provider);

        await job.NotifyLateReturnRiskAsync(provider, config, default);

        ((CheckoutReminderTests.NotificationProxy)notifications).Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task FindDelayingPrevious_ReturnsConfirmedLateReturn_WhenPreviousAlreadyReturned()
    {
        var db = CreateContext(Guid.NewGuid().ToString());
        var now = DateTime.UtcNow;
        // B nhận xe trong tương lai (chưa tới giờ nhận) nhưng chuyến trước đã trả muộn
        // tới mức ReadyAt vượt giờ nhận của B.
        var start = now.AddMinutes(30);
        var actualReturnAt = now.AddMinutes(30);
        await SeedLateReturnScenarioAsync(db, start, previousHasCheckOut: true, actualReturnAt: actualReturnAt);
        var next = await db.Bookings.SingleAsync(b => b.Id == 902);
        var repo = new BookingRepository(db);

        var delaying = await BookingReturnRules.FindDelayingPreviousAsync(repo, next, default);

        delaying.Should().NotBeNull();
        delaying!.Value.Previous.Id.Should().Be(901);
        delaying.Value.ActualReturnAt.Should().Be(actualReturnAt);
    }

    [Fact]
    public async Task FindDelayingPrevious_PrefersNearestHoldingTrip_OverEarlierReturnedOne()
    {
        var db = CreateContext(Guid.NewGuid().ToString());
        var now = DateTime.UtcNow;
        var start = now.AddMinutes(30);
        // Chuyến A (901) đã trả muộn (ReadyAt > giờ nhận B)...
        await SeedLateReturnScenarioAsync(db, start, previousHasCheckOut: true, actualReturnAt: start.AddHours(3));
        // ...nhưng giữa A và B còn chuyến B1 (903) đang giữ xe, là chuyến chặn thực tế.
        db.Bookings.Add(new Booking
        {
            Id = 903, BookingCode = "BK-MID", VehicleId = 71, CustomerId = 700, OwnerId = 702,
            Status = "InProgress",
            StartDate = start.AddHours(-20), EndDate = start.AddHours(-4),
        });
        await db.SaveChangesAsync();
        var next = await db.Bookings.SingleAsync(b => b.Id == 902);
        var repo = new BookingRepository(db);

        var delaying = await BookingReturnRules.FindDelayingPreviousAsync(repo, next, default);

        // Bù giờ phải chờ biên bản CheckOut của B1 (bù theo chuỗi), không bù sớm theo A.
        delaying.Should().NotBeNull();
        delaying!.Value.Previous.Id.Should().Be(903);
        delaying.Value.ActualReturnAt.Should().BeNull();
    }

    [Fact]
    public async Task AcceptFlow_CompensatesImmediately_WhenLateReturnAlreadyConfirmed()
    {
        var db = CreateContext(Guid.NewGuid().ToString());
        var now = DateTime.UtcNow;
        var start = now.AddMinutes(-30);
        // Trả muộn 2h → ReadyAt = trả + 60 phút → trễ 3 giờ so với giờ nhận B.
        var actualReturnAt = now.AddMinutes(90);
        await SeedLateReturnScenarioAsync(db, start, previousHasCheckOut: true, actualReturnAt: actualReturnAt);
        var next = await db.Bookings.SingleAsync(b => b.Id == 902);
        next.LatePickupAcceptedAt = now.AddMinutes(-60);
        await db.SaveChangesAsync();
        var repo = new BookingRepository(db);
        var originalEndDate = next.EndDate;

        // Chuỗi xử lý của AcceptLatePickupAsync khi chuyến trước đã xác nhận trả muộn.
        var delaying = await BookingReturnRules.FindDelayingPreviousAsync(repo, next, default);
        delaying.Should().NotBeNull();
        var config = CreateConfig(m => m.Name == nameof(ISystemConfigService.GetIntAsync)
            ? Task.FromResult(10) : throw new NotSupportedException(m.Name));
        var compensation = await LateReturnCompensation.ApplyLatePickupHoursAsync(
            repo, config, delaying!.Value.Previous, delaying.Value.ActualReturnAt!.Value, default);

        compensation.Should().NotBeNull();
        compensation!.Hours.Should().Be(3m);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var reloaded = await db.Bookings.AsNoTracking().SingleAsync(b => b.Id == 902);
        reloaded.EndDate.Should().Be(originalEndDate.AddHours(3));
        reloaded.LatePickupCompensatedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task ApplyLatePickupHours_CapsExtensionAtPendingFollowingBooking()
    {
        var db = CreateContext(Guid.NewGuid().ToString());
        var now = DateTime.UtcNow;
        var start = now.AddMinutes(-90);
        await SeedLateReturnScenarioAsync(db, start);
        var next = await db.Bookings.SingleAsync(b => b.Id == 902);
        next.LatePickupAcceptedAt = now.AddMinutes(-120);
        // Chuyến kế tiếp còn Pending (chưa duyệt) vẫn phải chặn — có thể được chấp nhận sau.
        db.Bookings.Add(new Booking
        {
            Id = 903, BookingCode = "BK-FOLLOW", VehicleId = 71, CustomerId = 703, OwnerId = 702,
            Status = "Pending",
            StartDate = next.EndDate.AddHours(3), EndDate = next.EndDate.AddHours(30),
        });
        await db.SaveChangesAsync();
        var previous = await db.Bookings.SingleAsync(b => b.Id == 901);
        var repo = new BookingRepository(db);
        var originalEndDate = next.EndDate;

        var config = CreateConfig(m => m.Name == nameof(ISystemConfigService.GetIntAsync)
            ? Task.FromResult(10) : throw new NotSupportedException(m.Name));
        var result = await LateReturnCompensation.ApplyLatePickupHoursAsync(repo, config, previous, now.AddMinutes(30), default);

        result.Should().NotBeNull();
        result!.Hours.Should().Be(2m);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var reloaded = await db.Bookings.AsNoTracking().SingleAsync(b => b.Id == 902);
        reloaded.EndDate.Should().Be(originalEndDate.AddHours(2));
    }

    [Fact]
    public async Task ApplyLatePickupHours_IgnoresCancelledFollowingBooking()
    {
        var db = CreateContext(Guid.NewGuid().ToString());
        var now = DateTime.UtcNow;
        var start = now.AddMinutes(-90);
        await SeedLateReturnScenarioAsync(db, start);
        var next = await db.Bookings.SingleAsync(b => b.Id == 902);
        next.LatePickupAcceptedAt = now.AddMinutes(-120);
        db.Bookings.Add(new Booking
        {
            Id = 903, BookingCode = "BK-FOLLOW", VehicleId = 71, CustomerId = 703, OwnerId = 702,
            Status = "Cancelled",
            StartDate = next.EndDate.AddHours(3), EndDate = next.EndDate.AddHours(30),
        });
        await db.SaveChangesAsync();
        var previous = await db.Bookings.SingleAsync(b => b.Id == 901);
        var repo = new BookingRepository(db);
        var originalEndDate = next.EndDate;

        var config = CreateConfig(m => m.Name == nameof(ISystemConfigService.GetIntAsync)
            ? Task.FromResult(10) : throw new NotSupportedException(m.Name));
        var result = await LateReturnCompensation.ApplyLatePickupHoursAsync(repo, config, previous, now.AddMinutes(30), default);

        result.Should().NotBeNull();
        result!.Hours.Should().Be(3m); // Chuyến sau đã hủy không còn chặn lịch.
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        (await db.Bookings.AsNoTracking().SingleAsync(b => b.Id == 902)).EndDate.Should().Be(originalEndDate.AddHours(3));
    }

    [Fact]
    public async Task ApplyLatePickupHours_NotesHistory_WhenNoRoomForCompensation()
    {
        var db = CreateContext(Guid.NewGuid().ToString());
        var now = DateTime.UtcNow;
        var start = now.AddMinutes(-90);
        await SeedLateReturnScenarioAsync(db, start);
        var next = await db.Bookings.SingleAsync(b => b.Id == 902);
        next.LatePickupAcceptedAt = now.AddMinutes(-120);
        // Chuyến kế tiếp chỉ cách EndDate 30 phút → không còn giờ trống nào để bù.
        db.Bookings.Add(new Booking
        {
            Id = 903, BookingCode = "BK-FOLLOW", VehicleId = 71, CustomerId = 703, OwnerId = 702,
            Status = "DepositPaid",
            StartDate = next.EndDate.AddMinutes(30), EndDate = next.EndDate.AddHours(30),
        });
        await db.SaveChangesAsync();
        var previous = await db.Bookings.SingleAsync(b => b.Id == 901);
        var repo = new BookingRepository(db);

        var config = CreateConfig(m => m.Name == nameof(ISystemConfigService.GetIntAsync)
            ? Task.FromResult(10) : throw new NotSupportedException(m.Name));
        var result = await LateReturnCompensation.ApplyLatePickupHoursAsync(repo, config, previous, now.AddMinutes(30), default);

        result.Should().BeNull();
        await db.SaveChangesAsync();
        (await db.Bookings.AsNoTracking().SingleAsync(b => b.Id == 902)).LatePickupCompensatedAt.Should().BeNull();
        (await db.BookingStatusHistory.CountAsync(h => h.BookingId == 902 && h.Note.Contains("không thể bù giờ")))
            .Should().Be(1);
    }

    [Fact]
    public async Task ApplyLatePickupHours_SkipsWhenDelayWithinGraceMinutes()
    {
        var db = CreateContext(Guid.NewGuid().ToString());
        var now = DateTime.UtcNow;
        // readyAt chỉ muộn 5 phút so với giờ nhận B — nằm trong ân hạn 10 phút, không tính giờ trễ.
        var start = now.AddMinutes(-5);
        await SeedLateReturnScenarioAsync(db, start);
        var next = await db.Bookings.SingleAsync(b => b.Id == 902);
        next.LatePickupAcceptedAt = now.AddHours(-1);
        await db.SaveChangesAsync();
        var previous = await db.Bookings.SingleAsync(b => b.Id == 901);
        var repo = new BookingRepository(db);
        var originalEndDate = next.EndDate;
        var config = CreateConfig(m => m.Name == nameof(ISystemConfigService.GetIntAsync)
            ? Task.FromResult(10) : throw new NotSupportedException(m.Name));

        var result = await LateReturnCompensation.ApplyLatePickupHoursAsync(
            repo, config, previous, start.AddMinutes(-55), default);

        result.Should().BeNull();
        db.ChangeTracker.Clear();
        var reloaded = await db.Bookings.AsNoTracking().SingleAsync(b => b.Id == 902);
        reloaded.EndDate.Should().Be(originalEndDate);
        reloaded.LatePickupCompensatedAt.Should().BeNull();
    }

    [Fact]
    public async Task AutoCancel_KeepsCompensatedBooking_WithinCheckInWindow()
    {
        var (wallet, db) = CreateService(Guid.NewGuid().ToString());
        var next = await SeedJobScenarioAsync(db, DateTime.UtcNow.AddHours(-25), previousHasCheckOut: true);
        // Đã bù giờ cách đây 1 giờ — khách vẫn trong cửa sổ check-in mới, chưa được hủy no-show.
        next.LatePickupCompensatedAt = DateTime.UtcNow.AddHours(-1);
        next.LatePickupCompensationHours = 3m;
        await db.SaveChangesAsync();

        var config = CreateConfig(m => m.Name == nameof(ISystemConfigService.GetIntAsync)
            ? Task.FromResult(24) : throw new NotSupportedException(m.Name));
        using var provider = CreateAutoCancelProvider(db, wallet, config);
        await CreateJob(provider).AutoCancelOverdueBookingsAsync(provider, config, default);

        db.ChangeTracker.Clear();
        var result = await db.Bookings.SingleAsync(b => b.Id == next.Id);
        result.Status.Should().Be("DepositPaid");
        result.CancellationSource.Should().BeNull();
    }

    [Fact]
    public async Task TryIssueRebookVoucher_SkipsWhenCustomerReachedMonthlyLimit()
    {
        var db = CreateContext(Guid.NewGuid().ToString());
        var now = DateTime.UtcNow;
        var booking = new Booking
        {
            Id = 952, BookingCode = "BK-2026-0003", VehicleId = 71,
            CustomerId = CustomerId, OwnerId = OwnerId,
            Status = "Cancelled", CancellationSource = "PreviousBookingLateReturn",
            StartDate = now.AddHours(-3), EndDate = now.AddDays(2),
            TotalAmount = 1_000_000m,
        };
        db.Bookings.Add(booking);
        // Khách đã nhận đủ 2 voucher LRTN trong tháng này.
        var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        db.Promotions.AddRange(
            new Promotion { Code = "LRTN-BK-0001", CustomerId = CustomerId, CreatedAt = monthStart.AddHours(12) },
            new Promotion { Code = "LRTN-BK-0002", CustomerId = CustomerId, CreatedAt = monthStart.AddHours(13) });
        await db.SaveChangesAsync();

        var promoRepo = new PromotionRepository(db);
        var config = CreateConfig((m, args) => m.Name switch
        {
            nameof(ISystemConfigService.GetIntAsync) => Task.FromResult(
                (string)args![0]! == SystemConfigKeys.LateReturnVoucherMonthlyLimitPerCustomer ? 2 : 30),
            nameof(ISystemConfigService.GetDecimalAsync) => Task.FromResult(30m),
            nameof(ISystemConfigService.GetBoolAsync) => Task.FromResult(false),
            _ => throw new NotSupportedException(m.Name),
        });
        var notifications = DispatchProxy.Create<INotificationService, CheckoutReminderTests.NotificationProxy>();

        await LateReturnCompensation.TryIssueRebookVoucherAsync(
            promoRepo, config, notifications, NullLogger<BookingWalletServiceTests>.Instance, booking, now, default);

        db.ChangeTracker.Clear();
        (await db.Promotions.AsNoTracking().AnyAsync(p => p.Code == "LRTN-BK-2026-0003")).Should().BeFalse();
        ((CheckoutReminderTests.NotificationProxy)notifications).Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task TryIssueRebookVoucher_SmallBooking_FloorNeverExceedsCap()
    {
        var db = CreateContext(Guid.NewGuid().ToString());
        var now = DateTime.UtcNow;
        var booking = new Booking
        {
            Id = 953, BookingCode = "BK-2026-0004", VehicleId = 71,
            CustomerId = CustomerId, OwnerId = OwnerId,
            Status = "Cancelled", CancellationSource = "PreviousBookingLateReturn",
            StartDate = now.AddHours(-3), EndDate = now.AddDays(2),
            TotalAmount = 20_000m, // trần 30% = 6.000đ < sàn thô 10.000đ
        };
        db.Bookings.Add(booking);
        await db.SaveChangesAsync();

        var promoRepo = new PromotionRepository(db);
        var config = CreateConfig((m, _) => m.Name switch
        {
            nameof(ISystemConfigService.GetDecimalAsync) => Task.FromResult(30m),
            nameof(ISystemConfigService.GetIntAsync) => Task.FromResult(30),
            nameof(ISystemConfigService.GetBoolAsync) => Task.FromResult(false),
            _ => throw new NotSupportedException(m.Name),
        });
        var notifications = DispatchProxy.Create<INotificationService, CheckoutReminderTests.NotificationProxy>();

        await LateReturnCompensation.TryIssueRebookVoucherAsync(
            promoRepo, config, notifications, NullLogger<BookingWalletServiceTests>.Instance, booking, now, default);

        db.ChangeTracker.Clear();
        var voucher = await db.Promotions.AsNoTracking().SingleAsync();
        // Sàn hạ xuống bằng trần: voucher không bao giờ vượt phần trăm đã chốt của đơn thuê.
        voucher.DiscountValue.Should().Be(6_000m);
        voucher.MaxDiscountAmount.Should().Be(6_000m);
        voucher.DiscountValue.Should().BeLessThanOrEqualTo(booking.TotalAmount * 30m / 100m);
    }

    [Fact]
    public async Task NotifyLateReturnRisk_EscalatesOverdueReturn_ToSupportTicket()
    {
        var db = CreateContext(Guid.NewGuid().ToString());
        var now = DateTime.UtcNow;
        await SeedLateReturnScenarioAsync(db, now.AddMinutes(30));
        // Chuyến trước đã quá hạn trả 3 giờ — vượt ngưỡng leo thang.
        var previous = await db.Bookings.SingleAsync(b => b.Id == 901);
        previous.EndDate = now.AddHours(-3);
        await db.SaveChangesAsync();

        var config = CreateConfig((m, args) => m.Name switch
        {
            nameof(ISystemConfigService.GetIntAsync) => Task.FromResult(
                (string)args![0]! == SystemConfigKeys.LateReturnEscalationHours ? 1 : 24),
            _ => throw new NotSupportedException(m.Name),
        });
        var notifications = DispatchProxy.Create<INotificationService, CheckoutReminderTests.NotificationProxy>();
        var tickets = new List<(CreateSupportTicketRequest Request, long CustomerId)>();
        var support = DispatchProxy.Create<ISupportTicketService, ConfigProxy>();
        ((ConfigProxy)support).Handler = (_, args) =>
        {
            tickets.Add(((CreateSupportTicketRequest)args![0]!, (long)args[1]!));
            return Task.CompletedTask;
        };
        using var provider = new ServiceCollection()
            .AddSingleton<IBookingRepository>(new BookingRepository(db))
            .AddSingleton(notifications)
            .AddSingleton(support)
            .BuildServiceProvider();
        var job = CreateJob(provider);

        await job.NotifyLateReturnRiskAsync(provider, config, default);

        tickets.Should().ContainSingle();
        tickets[0].Request.BookingId.Should().Be(901);
        tickets[0].Request.Category.Should().Be("LateReturn");
        tickets[0].Request.Priority.Should().Be("High");
        tickets[0].CustomerId.Should().Be(700);
    }

    [Fact]
    public async Task NotifyLateReturnRisk_SkipsEscalation_WhenOpenTicketExists()
    {
        var db = CreateContext(Guid.NewGuid().ToString());
        var now = DateTime.UtcNow;
        await SeedLateReturnScenarioAsync(db, now.AddMinutes(30));
        var previous = await db.Bookings.SingleAsync(b => b.Id == 901);
        previous.EndDate = now.AddHours(-3);
        db.SupportTickets.Add(new SupportTicket { BookingId = 901, Status = "Open" });
        await db.SaveChangesAsync();

        var config = CreateConfig((m, args) => m.Name switch
        {
            nameof(ISystemConfigService.GetIntAsync) => Task.FromResult(
                (string)args![0]! == SystemConfigKeys.LateReturnEscalationHours ? 1 : 24),
            _ => throw new NotSupportedException(m.Name),
        });
        var notifications = DispatchProxy.Create<INotificationService, CheckoutReminderTests.NotificationProxy>();
        var tickets = new List<(CreateSupportTicketRequest Request, long CustomerId)>();
        var support = DispatchProxy.Create<ISupportTicketService, ConfigProxy>();
        ((ConfigProxy)support).Handler = (_, args) =>
        {
            tickets.Add(((CreateSupportTicketRequest)args![0]!, (long)args[1]!));
            return Task.CompletedTask;
        };
        using var provider = new ServiceCollection()
            .AddSingleton<IBookingRepository>(new BookingRepository(db))
            .AddSingleton(notifications)
            .AddSingleton(support)
            .BuildServiceProvider();
        var job = CreateJob(provider);

        await job.NotifyLateReturnRiskAsync(provider, config, default);

        tickets.Should().BeEmpty();
    }
}

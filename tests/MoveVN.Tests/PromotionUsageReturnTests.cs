using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;

namespace MoveVN.Tests;

public class PromotionUsageReturnTests
{
    [Fact]
    public async Task ReturnPromotionUsage_Twice_DecrementsUsageCountOnlyOnce()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);
        db.Promotions.Add(new Promotion
        {
            Id = 1,
            Code = "PROMO1",
            Name = "Khuyen mai",
            DiscountType = "Fixed",
            DiscountValue = 50_000m,
            MaxUsageCount = 10,
            UsageCount = 5,
            IsActive = true,
            ApprovalStatus = "Approved",
        });
        db.PromotionUsages.Add(new PromotionUsage
        {
            PromotionId = 1,
            BookingId = 7,
            UserId = 202,
            DiscountAmount = 50_000m,
        });
        await db.SaveChangesAsync();

        var repo = new BookingRepository(db);

        // Lần 1: booking kết thúc không thành công → trả lượt.
        await repo.ReturnPromotionUsageAsync(7);
        await db.SaveChangesAsync();

        // Lần 2: job chạy lặp / hủy kép chạy lại → không được trả hai lần.
        await repo.ReturnPromotionUsageAsync(7);
        await db.SaveChangesAsync();

        (await db.Promotions.AsNoTracking().FirstAsync(p => p.Id == 1))
            .UsageCount.Should().Be(4);

        // History is preserved: the row is flagged released, never deleted, so
        // reconciliation can still explain historical discounts.
        var usage = await db.PromotionUsages.AsNoTracking().SingleAsync();
        usage.IsReleased.Should().BeTrue();
        usage.ReleasedAt.Should().NotBeNull();
        usage.DiscountAmount.Should().Be(50_000m);
    }
}
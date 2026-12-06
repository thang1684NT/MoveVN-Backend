using System.Text.Json;
using FluentAssertions;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.Contracts.DTOs;
using MoveVN.Domain.Entities;
using Xunit;

namespace MoveVN.Tests;

public class ContractSurchargeTermPresentationTests
{
    private static ContractSurchargeTerm Sample() => new()
    {
        PolicySource = "Owner", FeeType = "LateReturn", Name = "Phí trả trễ",
        Description = "Điều khoản riêng của xe.", CalculationMethod = "PerHour",
        UnitPrice = 100_000m, LateGraceHours = 1m, LateDayThresholdHours = 6m,
        LateDailyRate = 1_000_000m, MaxAmount = 2_000_000m
    };

    [Fact]
    public void OwnerDescription_DoesNotHideStructuredAmountsBehindFreeText()
    {
        var text = Sample().DisplayDescription;
        text.Should().Contain("do chủ xe quy định").And.Contain("Miễn phí 1 giờ")
            .And.Contain("100.000 VNĐ/giờ").And.Contain("vượt 6 giờ")
            .And.Contain("1.000.000 VNĐ/ngày").And.Contain("toàn bộ thời gian trả trễ")
            .And.Contain("phần ngày lẻ làm tròn lên").And.Contain("2.000.000 VNĐ")
            .And.Contain("Điều khoản riêng của xe.");
    }

    [Fact]
    public void LegacySnapshot_IsNotMislabelledAsNewSystemPolicy()
    {
        var term = Sample();
        term.PolicySource = null;
        var json = JsonSerializer.Serialize(term);
        var restored = JsonSerializer.Deserialize<ContractSurchargeTerm>(json)!;
        restored.DisplayDescription.Should().Contain("đã lưu trong hợp đồng")
            .And.NotContain("mặc định của MoveVN").And.NotContain("do chủ xe quy định");
        restored.UnitPrice.Should().Be(100_000m);
    }

    [Fact]
    public void ThresholdWithoutDailyRate_DoesNotPromiseAnUnconfiguredDailyCharge()
    {
        var term = Sample();
        term.LateDailyRate = null;
        term.MaxAmount = null;
        term.DisplayDescription.Should().NotContain("vượt 6 giờ").And.NotContain("/ngày")
            .And.Contain("không quy định mức phí tối đa");
    }

    [Fact]
    public void DailyTerm_ShowsDaysInsteadOfHourlyRate_AndHandlesFractionalHours()
    {
        var term = Sample();
        term.CalculationMethod = "PerDay";
        term.LateGraceHours = 0.5m;
        term.LateDailyRate = null;
        term.DisplayDescription.Should().Contain("Miễn phí 0,5 giờ").And.Contain("100.000 VNĐ/ngày")
            .And.NotContain("100.000 VNĐ/giờ");
    }

    [Theory]
    [InlineData(3, 200000)]
    [InlineData(7, 1000000)]
    [InlineData(25, 2000000)]
    public void DisplayedTerms_AreTheSameValuesUsedByTheFeeCalculator(int hours, int expected)
    {
        var term = Sample();
        var booking = new Booking { EndDate = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc) };
        var saved = new BookingSurchargeTerm {
            CalculationMethod = term.CalculationMethod, UnitPrice = term.UnitPrice,
            LateGraceHours = term.LateGraceHours, LateDayThresholdHours = term.LateDayThresholdHours,
            LateDailyRate = term.LateDailyRate, MaxAmount = term.MaxAmount
        };
        LateReturnSurchargeCalculator.Calculate(booking, booking.EndDate.AddHours(hours), saved)!
            .Amount.Should().Be(expected);
    }
}

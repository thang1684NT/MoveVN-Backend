using FluentAssertions;
using MoveVN.Application.Modules.Contracts.DTOs;
using MoveVN.Infrastructure.Services;
using Xunit;

namespace MoveVN.Tests;

public class ContractPdfGeneratorTests
{
    private static ContractContentDto SampleContent() => new()
    {
        Id = 1,
        BookingId = 11,
        ContractNumber = "HD-2026-0001",
        VerificationCode = "ABC123",
        Version = "1.0",
        Status = "PendingSigning",
        SignMethod = "OTP",
        OwnerId = 101,
        OwnerSignStatus = "NotSigned",
        CustomerId = 202,
        CustomerSignStatus = "NotSigned",
        CreatedAt = new DateTime(2026, 9, 1, 8, 0, 0, DateTimeKind.Utc),
        Data = new ContractSnapshot
        {
            ContractNumber = "HD-2026-0001",
            Version = "1.0",
            SignMethod = "OTP",
            BookingCode = "BK-2026-001",
            CreatedAt = new DateTime(2026, 9, 1, 8, 0, 0, DateTimeKind.Utc),
            Owner = new ContractPartyInfo
            {
                UserId = 101,
                FullName = "Nguyễn Văn A",
                Phone = "0901111222",
                Email = "a@example.com",
                NationalIdMasked = "079xxxxxxx",
                Address = "Hà Nội"
            },
            Customer = new ContractPartyInfo
            {
                UserId = 202,
                FullName = "Trần Thị B",
                Phone = "0903333444",
                Email = "b@example.com",
                NationalIdMasked = "026xxxxxxx",
                DriverLicenseClass = "B2",
                DriverLicenseNumber = "035123456",
                Address = "TP. HCM"
            },
            Vehicle = new ContractVehicleInfo
            {
                VehicleId = 31,
                Brand = "VinFast",
                Model = "VF 8",
                Variant = "Eco",
                VehicleType = "SUV",
                LicensePlate = "30A-12345",
                Year = 2024,
                Address = "Hà Nội",
                PricePerDay = 1_200_000
            },
            Schedule = new ContractScheduleInfo
            {
                StartDate = new DateTime(2026, 9, 10, 9, 0, 0),
                EndDate = new DateTime(2026, 9, 13, 18, 0, 0),
                TotalDays = 4,
                PickupAddress = "Hà Nội",
                ReturnAddress = "Hà Nội",
                CustomerNote = "Giao xe trước giờ thuê."
            },
            Money = new ContractMoneyInfo
            {
                BasePrice = 4_800_000,
                PlatformFee = 240_000,
                PromotionDiscount = 100_000,
                DepositAmount = 1_000_000,
                SecurityDepositAmount = 10_000_000,
                TotalAmount = 4_940_000
            },
            SurchargeTerms =
            [
                new ContractSurchargeTerm
                {
                    FeeType = "Overtime",
                    Name = "Phí trả xe trễ",
                    CalculationMethod = "PerHour",
                    UnitPrice = 100_000,
                    LateGraceHours = 1,
                    LateDayThresholdHours = 6,
                    MaxAmount = 1_000_000
                }
            ],
            PricingDetails =
            [
                new ContractPricingDay { RentalDate = new DateOnly(2026, 9, 10), BasePrice = 1_200_000, DemandRate = 1.0m, TotalAdjustment = 0, FinalDailyPrice = 1_200_000 },
                new ContractPricingDay { RentalDate = new DateOnly(2026, 9, 11), BasePrice = 1_200_000, DemandRate = 1.0m, TotalAdjustment = 0, FinalDailyPrice = 1_200_000 },
                new ContractPricingDay { RentalDate = new DateOnly(2026, 9, 12), BasePrice = 1_200_000, DemandRate = 1.0m, TotalAdjustment = 0, FinalDailyPrice = 1_200_000 },
                new ContractPricingDay { RentalDate = new DateOnly(2026, 9, 13), BasePrice = 1_200_000, DemandRate = 1.0m, TotalAdjustment = 0, FinalDailyPrice = 1_200_000 }
            ]
        }
    };

    [Fact]
    public void GeneratePdf_ReturnsValidPdfBytes()
    {
        var generator = new ContractPdfGenerator();

        var result = generator.GeneratePdf(SampleContent());

        result.Should().NotBeNull();
        result.Length.Should().BeGreaterThan(100);
        var header = System.Text.Encoding.ASCII.GetString(result, 0, 5);
        header.Should().Be("%PDF-");
    }

    [Fact]
    public void GeneratePdf_WithSignedBothParties_StillProducesValidPdf()
    {
        var content = SampleContent();
        content.Status = "Active";
        content.OwnerSignStatus = "Signed";
        content.OwnerSignedAt = new DateTime(2026, 9, 2, 10, 0, 0, DateTimeKind.Utc);
        content.CustomerSignStatus = "Signed";
        content.CustomerSignedAt = new DateTime(2026, 9, 2, 10, 5, 0, DateTimeKind.Utc);

        var generator = new ContractPdfGenerator();
        var result = generator.GeneratePdf(content);

        result.Should().NotBeNull();
        result.Length.Should().BeGreaterThan(100);
        var header = System.Text.Encoding.ASCII.GetString(result, 0, 5);
        header.Should().Be("%PDF-");
    }
}
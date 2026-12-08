using FluentAssertions;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Disputes.DTOs;
using MoveVN.Application.Modules.Disputes.Services;

namespace MoveVN.Tests;

public class DisputeCompensationAllocationTests
{
    [Theory]
    [InlineData("CustomerPaysOwner", 1_000_001, 70, 30, 700_001)]
    [InlineData("OwnerRefundsCustomer", 1_000_001, 70, 30, 300_000)]
    [InlineData("CustomerPaysOwner", 1, 50, 50, 1)]
    [InlineData("OwnerRefundsCustomer", 1, 50, 50, 0)]
    [InlineData("CustomerPaysOwner", 1_000_000, 0, 100, 0)]
    [InlineData("OwnerRefundsCustomer", 1_000_000, 0, 100, 1_000_000)]
    public void Split_ComputesWholeVndFromResponsibility_IgnoresClientTransferAmount(string direction, int total, int customer, int owner, int expected)
    {
        var request = new ResolveDisputeRequest { CompensationDirection = direction, CompensationAmount = 999,
            CompensationTotalAmount = total, CustomerResponsibilityPercent = customer, OwnerResponsibilityPercent = owner };
        DisputeCompensationAllocation.Normalize(request);
        request.CompensationAmount.Should().Be(expected);
    }

    [Theory]
    [InlineData(-1, 101, 100)]
    [InlineData(101, -1, 100)]
    [InlineData(60, 30, 100)]
    [InlineData(33.333, 66.667, 100)]
    [InlineData(50, 50, -1)]
    [InlineData(50, 50, 100.5)]
    [InlineData(50, 50, 1000000000001)]
    public void Split_RejectsInvalidPercentagesOrTotal(double customer, double owner, double total)
    {
        var request = new ResolveDisputeRequest { CompensationDirection = "CustomerPaysOwner", CompensationTotalAmount = (decimal)total,
            CustomerResponsibilityPercent = (decimal)customer, OwnerResponsibilityPercent = (decimal)owner };
        FluentActions.Invoking(() => DisputeCompensationAllocation.Normalize(request)).Should().Throw<ValidationException>();
    }

    [Fact]
    public void Split_RequiresAllAllocationFields_AndDisallowsAllocationForNoCompensation()
    {
        var request = new ResolveDisputeRequest { CompensationDirection = "CustomerPaysOwner", CompensationTotalAmount = 100 };
        FluentActions.Invoking(() => DisputeCompensationAllocation.Normalize(request)).Should().Throw<ValidationException>();
        request.CompensationDirection = "NoCompensation";
        request.CustomerResponsibilityPercent = request.OwnerResponsibilityPercent = 50;
        FluentActions.Invoking(() => DisputeCompensationAllocation.Normalize(request)).Should().Throw<ValidationException>();
    }

    [Fact]
    public void LegacyAmountOnlyRequest_KeepsItsExistingMeaning()
    {
        var request = new ResolveDisputeRequest { CompensationDirection = "CustomerPaysOwner", CompensationAmount = 275_000 };
        DisputeCompensationAllocation.Normalize(request);
        request.CompensationAmount.Should().Be(275_000);
        request.CompensationTotalAmount.Should().BeNull();
    }
}

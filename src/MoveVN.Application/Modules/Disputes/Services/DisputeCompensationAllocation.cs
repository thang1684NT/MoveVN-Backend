using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Disputes.DTOs;

namespace MoveVN.Application.Modules.Disputes.Services;

public static class DisputeCompensationAllocation
{
    // Requests from older clients keep their existing amount-only behavior.
    public static void Normalize(ResolveDisputeRequest request)
    {
        if (request.CompensationTotalAmount is null && request.CustomerResponsibilityPercent is null && request.OwnerResponsibilityPercent is null) return;
        if (request.CompensationDirection == "NoCompensation")
            throw new ValidationException(["Không nhập phân chia chi phí khi không phát sinh bồi thường."]);
        if (request.CompensationTotalAmount is not decimal total || total < 0 || total > 1_000_000_000_000m || decimal.Truncate(total) != total)
            throw new ValidationException(["Tổng chi phí phải là số nguyên VND từ 0 đến 1.000.000.000.000."]);
        if (request.CustomerResponsibilityPercent is not decimal customer || request.OwnerResponsibilityPercent is not decimal owner
            || customer < 0 || customer > 100 || owner < 0 || owner > 100
            || decimal.Round(customer, 2) != customer || decimal.Round(owner, 2) != owner || customer + owner != 100)
            throw new ValidationException(["Tỷ lệ khách thuê và chủ xe phải từ 0 đến 100%, tối đa 2 chữ số thập phân và tổng bằng 100%."]);

        var customerAmount = decimal.Round(total * customer / 100m, 0, MidpointRounding.AwayFromZero);
        // Preserve the total exactly even when the split includes a fractional VND.
        request.CompensationAmount = request.CompensationDirection == "CustomerPaysOwner" ? customerAmount : total - customerAmount;
    }
}

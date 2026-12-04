using System.Globalization;
using System.Text.RegularExpressions;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Modules.Disputes.DTOs;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Disputes.Services;

public static class DisputeOwnerPayment
{
    public static bool IsPayable(DisputeDetailResponse detail)
        => detail.ReportType == "TrafficFine"
            ? detail.Status != "Resolved" && detail.TrafficFine is { PaymentMode: "ReimburseOwner", Status: "AwaitingPayment", Amount: > 0 }
            : detail.Status == "AwaitingExternalSettlement" && detail.CompensationDirection == "CustomerPaysOwner"
                && !detail.CustomerExternalConfirmed && detail.ExternalSettlementAmount > 0;

    public static DisputeOwnerPaymentResponse? Create(DisputeDetailResponse detail, OwnerProfile? bank)
    {
        if (!IsPayable(detail) || bank is null || bank.UserId != detail.OwnerId
            || string.IsNullOrWhiteSpace(bank.BankName) || string.IsNullOrWhiteSpace(bank.BankAccountNumber)
            || string.IsNullOrWhiteSpace(bank.BankAccountHolderName)) return null;

        var amount = detail.ReportType == "TrafficFine" ? detail.TrafficFine!.Amount : detail.ExternalSettlementAmount;
        var result = new DisputeOwnerPaymentResponse
        {
            BankName = bank.BankName.Trim(),
            BankAccountNumber = bank.BankAccountNumber.Trim(),
            BankAccountHolderName = bank.BankAccountHolderName.Trim(),
            Amount = amount,
            // ASCII, bounded and unique to this case, including old bookings.
            TransferContent = $"MOVEVN TC {detail.Id} BK {detail.BookingId}"
        };
        var bin = BankBinResolver.Resolve(bank.BankBin, bank.BankName);
        if (Regex.IsMatch(bin, @"^[0-9]{6}$") && Regex.IsMatch(result.BankAccountNumber, @"^[a-zA-Z0-9]{1,34}$")
            && amount == decimal.Truncate(amount))
            result.QrCode = CreateQr(bin, result.BankAccountNumber, amount, result.TransferContent);
        return result;
    }

    private static string Tlv(string tag, string value) => tag + value.Length.ToString("D2", CultureInfo.InvariantCulture) + value;

    private static string CreateQr(string bin, string account, decimal amount, string content)
    {
        var beneficiary = Tlv("00", bin) + Tlv("01", account);
        var merchant = Tlv("00", "A000000727") + Tlv("01", beneficiary) + Tlv("02", "QRIBFTTA");
        var payload = Tlv("00", "01") + Tlv("01", "12") + Tlv("38", merchant) + Tlv("53", "704")
            + Tlv("54", amount.ToString("0", CultureInfo.InvariantCulture)) + Tlv("58", "VN")
            + Tlv("62", Tlv("08", content)) + "6304";
        var crc = 0xffff;
        foreach (var character in payload)
        {
            crc ^= character << 8;
            for (var bit = 0; bit < 8; bit++)
                crc = ((crc & 0x8000) != 0 ? (crc << 1) ^ 0x1021 : crc << 1) & 0xffff;
        }
        return payload + crc.ToString("X4", CultureInfo.InvariantCulture);
    }
}

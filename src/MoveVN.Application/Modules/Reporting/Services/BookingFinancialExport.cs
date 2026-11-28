using MoveVN.Application.Modules.Reporting.DTOs;

namespace MoveVN.Application.Modules.Reporting.Services;

public static class BookingFinancialExport
{
    public const string Scope = "Đơn tạo trong kỳ, số liệu tại thời điểm xuất. Tổng dự kiến loại đơn hủy/từ chối. Giao dịch thu/hoàn vẫn bao gồm các đơn này và không giới hạn ngày giao dịch. Trả trực tiếp và cọc tài sản chưa được xác nhận đã thu. Phí nền tảng đã nằm trong giá trị đơn; không cộng lại. Phí giao xe đã nằm trong giá trị đơn, ưu đãi đã được trừ. Ghi có ví chủ xe không phải số đã chuyển ngân hàng.";

    public static IEnumerable<object?[]> Rows(BookingFinancialAmounts f) =>
    [
        ["Giá trị đơn dự kiến (VND)", f.BookingValue], ["Cọc đặt xe yêu cầu (VND)", f.DepositRequired],
        ["Trả trực tiếp dự kiến, chưa xác nhận thu (VND)", f.DirectPaymentPlanned],
        ["Cọc tài sản theo đơn, ngoài tiền thuê (VND)", f.SecurityDeposit],
        ["Phí nền tảng theo đơn (VND)", f.PlatformFeePlanned], ["Phí giao xe đã gồm trong giá trị đơn (VND)", f.DeliveryFee],
        ["Ưu đãi đã trừ khỏi giá trị đơn (VND)", f.PromotionDiscount],
        ["Tiền thuê đã thu online (VND)", f.OnlineCollected], ["Tiền thuê đã hoàn online (VND)", f.OnlineRefunded],
        ["Tiền online sau hoàn (VND)", f.OnlineNet], ["Cọc đang giữ (VND)", f.EscrowHeld],
        ["Phí nền tảng đã ghi nhận của các đơn (VND)", f.PlatformFeeRecorded],
        ["Tiền thuê ghi có ví chủ xe, sau bù trừ (VND)", f.OwnerWalletNet], ["Tài trợ voucher ghi có chủ xe (VND)", f.SponsorSubsidy],
        ["Tổng phụ thu được theo dõi (VND)", f.Surcharges], ["Phụ thu đã thanh toán (VND)", f.SurchargesPaid],
        ["Phụ thu chưa xác nhận thanh toán (VND)", f.SurchargesOutstanding]
    ];
}

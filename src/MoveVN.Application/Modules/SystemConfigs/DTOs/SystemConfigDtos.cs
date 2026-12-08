namespace MoveVN.Application.Modules.SystemConfigs.DTOs;

public static class SystemConfigKeys
{
    public const string BookingAutoCancelEnabled = "booking_auto_cancel_enabled";
    public const string DisputeResponseHours = "dispute_response_hours";
    public const string DisputeSettlementHours = "dispute_settlement_hours";
    public const string DisputeFollowUpEnabled = "dispute_followup_enabled";
    public const string AutoCancelHours = "auto_cancel_hours";
    public const string OverdueCancelHours = "overdue_cancel_hours";
    public const string BookingPickupGraceMinutes = "booking_pickup_grace_minutes";
    public const string CheckInReminderHours = "checkin_reminder_hours";
    public const string CheckOutReminderHours = "checkout_reminder_hours";
    public const string BookingReminderEnabled = "booking_reminder_enabled";
    public const string BookingReminderScanMinutes = "booking_reminder_scan_minutes";
    public const string NotificationEmailEnabled = "notification_email_enabled";
    public const string RiskThreshold = "risk_threshold";
    public const string PlatformFeePercent = "platform_fee_pct";
    public const string PlatformWalletUserId = "platform_wallet_user_id";
    public const string DepositRatePercent = "deposit_rate_pct";
    public const string ContractLifecycleEnabled = "contract_lifecycle_enabled";
    public const string ContractLifecycleScanMinutes = "contract_lifecycle_scan_minutes";
    public const string ContractSignReminderHours = "contract_sign_reminder_hours";
    public const string ExtTopupPayWindowHours = "ext_topup_pay_window_hours";
    public const string ExtSignWindowHours = "ext_sign_window_hours";
    public const string DeliveryFreeRadiusKm = "delivery_free_radius_km";
    public const string DeliveryFeePerKm = "delivery_fee_per_km";
    public const string DeliveryMaxRadiusKm = "delivery_max_radius_km";
    public const string WithdrawalMinAmount = "withdrawal_min_amount";
    public const string WithdrawalMaxAmount = "withdrawal_max_amount";
    public const string CheckoutAutoConfirmEnabled = "checkout_auto_confirm_enabled";
    public const string CheckInReportAutoConfirmEnabled = "checkin_report_auto_confirm_enabled";
    public const string CheckInReportAutoConfirmHours = "checkin_report_auto_confirm_hours";
    public const string CheckOutReportAutoConfirmEnabled = "checkout_report_auto_confirm_enabled";
    public const string CheckOutReportAutoConfirmHours = "checkout_report_auto_confirm_hours";
    public const string CheckoutAutoConfirmHours = "checkout_auto_confirm_hours";
    public const string CheckoutCustomerAutoConfirmEnabled = "checkout_customer_auto_confirm_enabled";
    public const string CheckoutCustomerAutoConfirmHours = "checkout_customer_auto_confirm_hours";
    public const string SponsorObligationRecording = "sponsor_obligation_recording_enabled";
    public const string SponsorSystemSharedEnabled = "sponsor_system_shared_enabled";
    public const string SponsorBudgetTotal = "sponsor_budget_total";
    public const string SponsorBudgetPeriodDays = "sponsor_budget_period_days";
    public const string SponsorMaxPerVoucher = "sponsor_max_per_voucher";
    public const string PromotionMaxUsesPerCustomer = "promotion_max_uses_per_customer";
    public const string ReturningStuckHours = "returning_stuck_hours";
    public const string GpsRetentionDays = "gps_retention_days";
    public const string GpsTrackingEnabled = "gps_tracking_enabled";
    public const string LateReturnRiskNotifyHours = "late_return_risk_notify_hours";
    public const string LateReturnVoucherCapPercent = "late_return_voucher_cap_percent";
    public const string LateReturnVoucherValidityDays = "late_return_voucher_validity_days";
    public const string LateReturnVoucherMonthlyLimitPerCustomer = "late_return_voucher_monthly_limit_per_customer";
    public const string LateReturnCompensationGraceMinutes = "late_return_compensation_grace_minutes";
    public const string LatePickupCompensatedCheckInWindowHours = "late_pickup_compensated_checkin_window_hours";
    public const string LateReturnEscalationHours = "late_return_escalation_hours";

    /// <summary>Mặc định số ngày giữ điểm GPS thô trong Mongo (admin đổi được).</summary>
    public const int GpsRetentionDaysDefault = 60;

    public static readonly IReadOnlyList<SystemConfigDefinition> Definitions =
    [
        new(DisputeResponseHours, "Dispute", "Thời hạn phản hồi tranh chấp (giờ)", "int", "72", "Quá hạn thì nhắc việc; chỉ chuyển Admin khi đã có phương án xử lý được ghi nhận. Không tự chấp nhận kết quả.", 1, 720),
        new(DisputeSettlementHours, "Dispute", "Thời hạn theo dõi quyết toán (giờ)", "int", "72", "Quá hạn xác nhận tiền trực tiếp: yêu cầu Admin đối soát, không tự ghi đã trả.", 1, 720),
        new(DisputeFollowUpEnabled, "Background jobs", "Theo dõi tranh chấp quá hạn", "bool", "true", "Nhắc hồ sơ quá hạn; chỉ chuyển Admin sau khi đã có phương án và đang chờ xác nhận hoặc quyết toán. Không tự chuyển tiền hoặc đóng hồ sơ."),
        new(BookingAutoCancelEnabled, "Background jobs", "Auto-cancel booking", "bool", "true", "Cho phép job tự động hủy booking hết hạn."),
        new(AutoCancelHours, "Background jobs", "Giờ chờ owner phản hồi", "int", "24", "Số giờ booking Pending được giữ trước khi tự động từ chối."),
        new(OverdueCancelHours, "Background jobs", "Giờ trễ nhận xe trước khi hủy", "int", "24", "Số giờ sau StartDate mà không check-in thì booking DepositPaid tự động bị hủy."),
        new(BookingPickupGraceMinutes, "Booking", "Thời gian gia hạn ký & thanh toán sau giờ nhận (phút)", "int", "60", "Số phút sau giờ nhận xe mà khách vẫn được ký hợp đồng và thanh toán cọc nếu booking đã được duyệt.", 0, 180),
        new(BookingReminderEnabled, "Background jobs", "Reminder check-in/out", "bool", "true", "Cho phép gửi nhắc check-in/check-out tự động."),
        new(BookingReminderScanMinutes, "Background jobs", "Tần suất quét reminder", "int", "5", "Số phút giữa hai lần quét; giới hạn 1-5 phút để phát hiện trả xe trễ."),
        new(ContractLifecycleEnabled, "Background jobs", "Contract lifecycle job", "bool", "true", "Cho phép job tự động đánh dấu hợp đồng chưa ký là Overdue và gửi nhắc ký hợp đồng."),
        new(ContractLifecycleScanMinutes, "Background jobs", "Tần suất quét contract", "int", "60", "Số phút giữa hai lần quét trạng thái hợp đồng."),
        new(ContractSignReminderHours, "Reminder", "Nhắc ký hợp đồng trước", "int", "24", "Số giờ trước thời điểm nhận xe để gửi nhắc ký hợp đồng."),
        new(CheckInReminderHours, "Reminder", "Nhắc check-in trước", "int", "2", "Số giờ trước thời điểm nhận xe để gửi nhắc."),
        new(CheckOutReminderHours, "Reminder", "Nhắc check-out trước", "int", "2", "Số giờ trước thời điểm trả xe để gửi nhắc."),
        new(NotificationEmailEnabled, "Notification", "Gửi email notification", "bool", "true", "Bật/tắt email kèm notification hệ thống."),
        new(RiskThreshold, "Risk", "Ngưỡng risk score", "decimal", "70", "Ngưỡng điểm rủi ro để đánh dấu booking cần theo dõi.", 0, 100),
        new(PlatformFeePercent, "Finance", "Phí nền tảng mặc định (%)", "decimal", "10", "Tỷ lệ phí nền tảng mặc định khi không có quy tắc phí phù hợp.", 0, 100),
        new(PlatformWalletUserId, "Finance", "Tài khoản ví nền tảng", "int", "0", "User ID của Admin nhận phí nền tảng. Bắt buộc cấu hình khi hệ thống có nhiều Admin.", 0, int.MaxValue),
        new(DepositRatePercent, "Finance", "Tỷ lệ cọc mặc định (%)", "decimal", "20", "Tỷ lệ tiền cọc mặc định khi xe không có tỷ lệ cọc riêng.", 0, 100),
        new(ExtTopupPayWindowHours, "Finance", "Thời gian thanh toán cọc bổ sung (giờ)", "int", "24", "Số giờ khách được thanh toán cọc bổ sung bằng PayOS sau khi gia hạn; quá hạn sẽ hủy gia hạn."),
        new(ExtSignWindowHours, "Finance", "Thời gian ký hợp đồng gia hạn (giờ)", "int", "48", "Số giờ sau khi tạo hợp đồng gia hạn mà chưa ký đầy đủ và không còn hạn thanh toán cọc bổ sung thì hủy gia hạn, trả hợp đồng cũ về Active."),
        new(DeliveryFreeRadiusKm, "Delivery", "Bán kính giao xe miễn phí (km)", "decimal", "5", "Khoảng cách từ vị trí xe đến điểm nhận xe được miễn phí giao xe.", 0, 1000),
        new(DeliveryFeePerKm, "Delivery", "Phí giao xe mỗi km vượt (VND)", "decimal", "10000", "Phí giao xe tính cho mỗi km vượt qua bán kính miễn phí.", 0, 1000000),
        new(DeliveryMaxRadiusKm, "Delivery", "Bán kính giao xe tối đa (km)", "decimal", "50", "Vượt qua bán kính này thì không cho đặt xe, khách phải chọn điểm nhận gần hơn.", 1, 10000),
        new(WithdrawalMinAmount, "Finance", "Số tiền rút tối thiểu (VND)", "decimal", "5000", "Số tiền tối thiểu cho mỗi yêu cầu rút tiền.", 0, 1000000000),
        new(WithdrawalMaxAmount, "Finance", "Số tiền rút tối đa (VND)", "decimal", "100000000", "Số tiền tối đa cho mỗi yêu cầu rút tiền.", 0, 10000000000),
        new(CheckInReportAutoConfirmEnabled, "Booking", "Tự duyệt biên bản nhận xe (check-in)", "bool", "false", "Bật để hệ thống duyệt biên bản khi khách quên xác nhận; cần hợp đồng hiệu lực, không có tranh chấp hoặc yêu cầu lập lại."),
        new(CheckInReportAutoConfirmHours, "Booking", "Thời gian chờ tự duyệt check-in (giờ)", "int", "1", "Tính từ lần lập/lập lại biên bản mới nhất. Job kiểm tra mỗi phút, không duyệt trước hạn.", 1, 720),
        new(CheckOutReportAutoConfirmEnabled, "Booking", "Tự duyệt biên bản trả xe (check-out)", "bool", "false", "Bật để duyệt biên bản khi khách quên xác nhận, nếu không có tranh chấp. Phụ phí chuyển sang chưa thanh toán; không trừ ví hoặc ghi đã trả tiền ở bước tự duyệt."),
        new(CheckOutReportAutoConfirmHours, "Booking", "Thời gian chờ tự duyệt check-out (giờ)", "int", "1", "Tính từ phiên bản biên bản trả xe mới nhất. Tách biệt với thời gian chủ xe xác nhận nhận lại xe.", 1, 720),
        new(CheckoutAutoConfirmEnabled, "Background jobs", "Tự động xác nhận chủ xe đã nhận lại xe", "bool", "true", "Cho phép job tự động chuyển booking Returned sang Completed khi không có tranh chấp sau khi trả xe."),
        new(CheckoutAutoConfirmHours, "Background jobs", "Giờ tự động xác nhận trả xe", "int", "72", "Số giờ sau khi khách trả xe mà không có tranh chấp thì hệ thống tự động xác nhận chủ đã nhận xe."),
        new(CheckoutCustomerAutoConfirmEnabled, "Background jobs", "Tự xác nhận biên bản trả thay khách", "bool", "true", "Cho phép job tự động xác nhận biên bản trả xe thay khách khi khách không phản hồi sau thời gian chờ và không có tranh chấp/yêu cầu hỗ trợ đang mở. Phụ thu chuyển Unpaid và được xử lý ở bước quyết toán escrow."),
        new(CheckoutCustomerAutoConfirmHours, "Background jobs", "Giờ chờ khách xác nhận trả xe", "int", "72", "Số giờ sau khi có biên bản trả xe mà khách không xác nhận thì hệ thống tự xác nhận thay khách (chỉ khi không có tranh chấp/yêu cầu hỗ trợ đang mở).", 1, 720),
        new(ReturningStuckHours, "Finance", "Thời gian cảnh báo trả xe bị treo (giờ)", "int", "24", "Số giờ booking Returned chờ xác nhận trước khi xuất hiện trong cảnh báo tài chính.", 1, 720),
        new(SponsorObligationRecording, "Voucher", "Ghi nhận nghĩa vụ tài trợ", "bool", "false", "Bật để hệ thống ghi lại một khoản 'nghĩa vụ tài trợ' (trạng thái Pending, CHƯA chi tiền) ngay khi khách tạo booking có áp voucher. Mặc định TẮT. Bật cờ này chỉ để theo dõi công nợ, KHÔNG thay thế bước phê duyệt nghiệp vụ."),
        new(SponsorSystemSharedEnabled, "Voucher", "Bật voucher do nền tảng tài trợ (SYSTEM/SHARED)", "bool", "false", "Cho phép dùng voucher mà NỀN TẢNG (MoveVN) chịu tiền: SYSTEM = nền tảng chịu 100%; SHARED = nền tảng chịu theo tỷ lệ chia. Mặc định TẮT ở mọi môi trường. Chỉ bật sau khi đã kiểm chứng luồng tiền/hoàn tiền/giải ngân VÀ đã nhập ngân sách kỳ + trần mỗi voucher lớn hơn 0. Độc lập với cờ 'Ghi nhận nghĩa vụ tài trợ'."),
        new(SponsorBudgetTotal, "Voucher", "Ngân sách tài trợ tối đa mỗi kỳ (VND)", "decimal", "0", "Tổng số tiền nền tảng chịu cho voucher SYSTEM/SHARED trong MỘT KỲ ngân sách. Bắt buộc lớn hơn 0 khi bật voucher tài trợ; quá hạn mức thì voucher SYSTEM/SHARED bị từ chối. Giá trị 0/âm/thiếu KHÔNG phải là không giới hạn — hệ thống sẽ từ chối mọi lượt áp voucher tài trợ mới.", 0, 10000000000),
        new(SponsorBudgetPeriodDays, "Voucher", "Độ dài kỳ ngân sách (ngày)", "int", "30", "Số ngày của một kỳ ngân sách tài trợ. Hạn mức được cấp lại theo từng kỳ; phần đã cam kết trong kỳ hiện tại dùng để kiểm tra còn đủ ngân sách hay không.", 1, 366),
        new(SponsorMaxPerVoucher, "Voucher", "Trần tài trợ cho mỗi lượt voucher (VND)", "decimal", "0", "Số tiền tối đa nền tảng chịu cho MỘT lượt áp voucher SYSTEM/SHARED. Bắt buộc lớn hơn 0 khi bật voucher tài trợ; phần nền tảng phải chịu vượt trần thì lượt áp voucher bị từ chối. Giá trị 0/âm/thiếu KHÔNG phải là không giới hạn.", 0, 1000000000),
        new(PromotionMaxUsesPerCustomer, "Voucher", "Số lượt dùng tối đa mỗi khách cho một voucher", "int", "0", "Giới hạn số booking còn hiệu lực mà MỘT khách được dùng cùng một mã khuyến mãi. Lượt đã hủy được trả lại nên không tính. Đặt 0 = không giới hạn (giữ nguyên hành vi cũ).", 0, 1000),
        new(GpsTrackingEnabled, "GPS", "Bật chia sẻ vị trí khi thuê", "bool", "false", "Bật/tắt toàn bộ chức năng chia sẻ vị trí: khách gửi điểm, chủ xe xem live và bản đồ tổng hợp. Mặc định TẮT — đây là tính năng tùy chọn, không bắt buộc để hoàn tất chuyến. Khi tắt, app không xin quyền vị trí; dữ liệu GPS cũ (phát lại) vẫn giữ tới hạn lưu."),
        new(GpsRetentionDays, "GPS", "Số ngày lưu điểm GPS (MongoDB)", "int", GpsRetentionDaysDefault.ToString(), "Điểm GPS thô tự động bị xoá sau số ngày này. Giảm xuống sẽ dọn dữ liệu cũ hơn ngưỡng mới ngay trong lần áp dụng kế tiếp (tối đa 10 phút).", 1, 365),
        new(LateReturnRiskNotifyHours, "Background jobs", "Cảnh báo xe có thể trả muộn (giờ)", "int", "24", "Số giờ trước thời điểm nhận xe để cảnh báo khách và chủ xe khi chuyến trước của xe đang quá hạn trả. Khách có thể chấp nhận chờ (hệ thống tự bù giờ) hoặc hủy miễn phí với hoàn 100% cọc.", 1, 168),
        new(LateReturnVoucherCapPercent, "Voucher", "Trần voucher bù trừ xe trả muộn (% giá trị đơn)", "decimal", "30", "Phần trăm tối đa trên tổng giá trị đơn thuê để cấp voucher bù trừ khi booking bị hủy do chuyến trước trả muộn. Voucher chia đôi chi phí giữa nền tảng và chủ xe (SHARED 50%).", 0, 100),
        new(LateReturnVoucherValidityDays, "Voucher", "Hiệu lực voucher bù trừ (ngày)", "int", "30", "Số ngày voucher bù trừ xe trả muộn còn hiệu lực kể từ khi được cấp.", 1, 365),
        new(LateReturnVoucherMonthlyLimitPerCustomer, "Voucher", "Hạn mức voucher bù trừ mỗi khách/tháng", "int", "2", "Số voucher bù trừ trả muộn tối đa một khách nhận được trong một tháng dương lịch. Đặt 0 = không giới hạn.", 0, 100),
        new(LateReturnCompensationGraceMinutes, "Booking", "Ân hạn bù giờ trả muộn (phút)", "int", "10", "Số phút chậm giờ nhận được miễn bù: chỉ khi chậm quá mức này khách B mới được cộng giờ thuê (làm tròn lên theo giờ).", 0, 120),
        new(LatePickupCompensatedCheckInWindowHours, "Background jobs", "Cửa sổ check-in sau khi bù giờ (giờ)", "int", "24", "Số giờ kể từ lúc booking được bù giờ trả muộn mà hệ thống giữ booking chờ khách đến check-in trước khi xét hủy theo no-show.", 1, 168),
        new(LateReturnEscalationHours, "Background jobs", "Giờ quá hạn trả xe trước khi leo thang (giờ)", "int", "48", "Chuyến thuê quá hạn trả quá số giờ này mà chưa có biên bản trả xe và chưa có phiếu hỗ trợ đang mở sẽ tự động mở phiếu hỗ trợ mức High.", 1, 720),
    ];
}

public record SystemConfigDefinition(
    string ConfigKey,
    string Category,
    string DisplayName,
    string DataType,
    string DefaultValue,
    string Description,
    decimal? MinValue = null,
    decimal? MaxValue = null);

public class SystemConfigResponse
{
    public int Id { get; set; }
    public string ConfigKey { get; set; } = string.Empty;
    public string ConfigValue { get; set; } = string.Empty;
    public string DataType { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? Description { get; set; }
    public long? UpdatedBy { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class UpdateSystemConfigRequest
{
    public List<UpdateSystemConfigItem> Items { get; set; } = [];
}

public class UpdateSystemConfigItem
{
    public string ConfigKey { get; set; } = string.Empty;
    public string ConfigValue { get; set; } = string.Empty;
}

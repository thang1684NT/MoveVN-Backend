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
    public const string CheckoutAutoConfirmHours = "checkout_auto_confirm_hours";
    public const string SponsorObligationRecording = "sponsor_obligation_recording_enabled";
    public const string SponsorSystemSharedEnabled = "sponsor_system_shared_enabled";
    public const string SponsorBudgetTotal = "sponsor_budget_total";
    public const string SponsorBudgetPeriodDays = "sponsor_budget_period_days";
    public const string SponsorMaxPerVoucher = "sponsor_max_per_voucher";

    public static readonly IReadOnlyList<SystemConfigDefinition> Definitions =
    [
        new(BookingAutoCancelEnabled, "Background jobs", "Auto-cancel booking", "bool", "true", "Cho phep job tu dong huy booking het han."),
        new(DisputeResponseHours, "Dispute", "Thời hạn phản hồi tranh chấp (giờ)", "int", "72", "Quá hạn phản hồi hoặc bổ sung bằng chứng: chuyển Admin, không tự chấp nhận kết quả.", 1, 720),
        new(DisputeSettlementHours, "Dispute", "Thời hạn theo dõi quyết toán (giờ)", "int", "72", "Quá hạn xác nhận tiền trực tiếp: yêu cầu Admin đối soát, không tự ghi đã trả.", 1, 720),
        new(DisputeFollowUpEnabled, "Background jobs", "Theo dõi tranh chấp quá hạn", "bool", "true", "Nhắc việc và chuyển Admin khi hồ sơ quá hạn; không tự chuyển tiền hoặc đóng hồ sơ."),
        new(AutoCancelHours, "Background jobs", "Gio cho owner phan hoi", "int", "24", "So gio booking Pending duoc giu truoc khi tu dong tu choi."),
        new(OverdueCancelHours, "Background jobs", "Gio tre nhan xe truoc khi huy", "int", "24", "So gio sau StartDate ma khong check-in thi booking DepositPaid tu dong bi huy."),
        new(BookingPickupGraceMinutes, "Booking", "Gia han han ky va thanh toan sau gio nhan (phut)", "int", "60", "So phut sau gio nhan xe ma khach van duoc ky hop dong va thanh toan coc neu booking da duoc duyet.", 0, 180),
        new(BookingReminderEnabled, "Background jobs", "Reminder check-in/out", "bool", "true", "Cho phep gui nhac check-in/check-out tu dong."),
        new(BookingReminderScanMinutes, "Background jobs", "Tan suat quet reminder", "int", "5", "So phut giua hai lan quet; gioi han 1-5 phut de phat hien tre tra xe."),
        new(ContractLifecycleEnabled, "Background jobs", "Contract lifecycle job", "bool", "true", "Cho phep job tu dong danh dau hop dong chua ky la Overdue va gui nhac ky hop dong."),
        new(ContractLifecycleScanMinutes, "Background jobs", "Tan suat quet contract", "int", "60", "So phut giua hai lan quet trang thai hop dong."),
        new(ContractSignReminderHours, "Reminder", "Nhac ky hop dong truoc", "int", "24", "So gio truoc thoi diem nhan xe de gui nhac ky hop dong."),
        new(CheckInReminderHours, "Reminder", "Nhac check-in truoc", "int", "2", "So gio truoc thoi diem nhan xe de gui nhac."),
        new(CheckOutReminderHours, "Reminder", "Nhac check-out truoc", "int", "2", "So gio truoc thoi diem tra xe de gui nhac."),
        new(NotificationEmailEnabled, "Notification", "Gui email notification", "bool", "true", "Bat/tat email di kem notification he thong."),
        new(RiskThreshold, "Risk", "Nguong risk score", "decimal", "70", "Nguong diem rui ro de danh dau booking can theo doi.", 0, 100),
        new(PlatformFeePercent, "Finance", "Phi nen tang mac dinh (%)", "decimal", "10", "Ty le phi nen tang mac dinh khi khong co quy tac phi phu hop.", 0, 100),
        new(PlatformWalletUserId, "Finance", "Tai khoan vi nen tang", "int", "0", "User ID cua Admin nhan phi nen tang. Bat buoc cau hinh khi he thong co nhieu Admin.", 0, int.MaxValue),
        new(DepositRatePercent, "Finance", "Ty le coc mac dinh (%)", "decimal", "20", "Ty le tien coc mac dinh khi xe khong co ty le coc rieng.", 0, 100),
        new(ExtTopupPayWindowHours, "Finance", "TG thanh toan coc bo sung (gio)", "int", "24", "So gio khach duoc thanh toan coc bo sung bang PayOS sau khi gia han; qua han se huy gia han."),
        new(ExtSignWindowHours, "Finance", "TG ky hop dong gia han (gio)", "int", "48", "So gio sau khi tao hop dong gia han ma chua ky day du va khong con han thanh toan coc bo sung thi huy gia han, tra hop dong cu ve Active."),
        new(DeliveryFreeRadiusKm, "Delivery", "Ban kinh giao xe mien phi (km)", "decimal", "5", "Khoang cach tu vi tri xe den diem nhan xe duoc mien phi giao xe.", 0, 1000),
        new(DeliveryFeePerKm, "Delivery", "Phi giao xe moi km vuot (VND)", "decimal", "10000", "Phi giao xe tinh cho moi km vuot qua ban kinh mien phi.", 0, 1000000),
        new(DeliveryMaxRadiusKm, "Delivery", "Ban kinh giao xe toi da (km)", "decimal", "50", "Vuot qua ban kinh nay thi khong cho dat xe, khach phai chon diem nhan gan hon.", 1, 10000),
        new(WithdrawalMinAmount, "Finance", "So tien rut toi thieu (VND)", "decimal", "5000", "So tien toi thieu cho moi yeu cau rut tien.", 0, 1000000000),
        new(WithdrawalMaxAmount, "Finance", "So tien rut toi da (VND)", "decimal", "100000000", "So tien toi da cho moi yeu cau rut tien.", 0, 10000000000),
        new(CheckoutAutoConfirmEnabled, "Background jobs", "Tu dong xac nhan da tra xe", "bool", "true", "Cho phep job tu dong chuyen booking Returned sang Completed khi khong co tranh chap sau khi tra xe."),
        new(CheckoutAutoConfirmHours, "Background jobs", "Gio tu dong xac nhan tra xe", "int", "72", "So gio sau khi khach tra xe ma khong co tranh chap thi he thong tu dong xac nhan chủ đã nhận xe.")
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
        new(CheckoutAutoConfirmEnabled, "Background jobs", "Tự động xác nhận đã trả xe", "bool", "true", "Cho phép job tự động chuyển booking Returned sang Completed khi không có tranh chấp sau khi trả xe."),
        new(CheckoutAutoConfirmHours, "Background jobs", "Giờ tự động xác nhận trả xe", "int", "72", "Số giờ sau khi khách trả xe mà không có tranh chấp thì hệ thống tự động xác nhận chủ đã nhận xe."),
        new(SponsorObligationRecording, "Voucher", "Ghi nhận nghĩa vụ tài trợ", "bool", "false", "Bật để hệ thống ghi lại một khoản 'nghĩa vụ tài trợ' (trạng thái Pending, CHƯA chi tiền) ngay khi khách tạo booking có áp voucher. Mặc định TẮT. Bật cờ này chỉ để theo dõi công nợ, KHÔNG thay thế bước phê duyệt nghiệp vụ."),
        new(SponsorSystemSharedEnabled, "Voucher", "Bật voucher do nền tảng tài trợ (SYSTEM/SHARED)", "bool", "false", "Cho phép dùng voucher mà NỀN TẢNG (MoveVN) chịu tiền: SYSTEM = nền tảng chịu 100%; SHARED = nền tảng chịu theo tỷ lệ chia. Mặc định TẮT ở mọi môi trường. Chỉ bật sau khi đã kiểm chứng luồng tiền/hoàn tiền/giải ngân. Độc lập với cờ 'Ghi nhận nghĩa vụ tài trợ'."),
        new(SponsorBudgetTotal, "Voucher", "Ngân sách tài trợ tối đa mỗi kỳ (VND)", "decimal", "0", "Tổng số tiền nền tảng chịu cho voucher SYSTEM/SHARED trong MỘT KỲ ngân sách. Quá hạn mức này thì voucher SYSTEM/SHARED bị từ chối. Đặt 0 = không giới hạn (chỉ nên dùng khi thử nghiệm).", 0, 10000000000),
        new(SponsorBudgetPeriodDays, "Voucher", "Độ dài kỳ ngân sách (ngày)", "int", "30", "Số ngày của một kỳ ngân sách tài trợ. Hạn mức được cấp lại theo từng kỳ; phần đã cam kết trong kỳ hiện tại dùng để kiểm tra còn đủ ngân sách hay không.", 1, 366),
        new(SponsorMaxPerVoucher, "Voucher", "Trần tài trợ cho mỗi lượt voucher (VND)", "decimal", "0", "Số tiền tối đa nền tảng chịu cho MỘT lượt áp voucher SYSTEM/SHARED. Nếu phần nền tảng phải chịu vượt trần này, lượt áp voucher bị từ chối. Đặt 0 = không giới hạn.", 0, 1000000000),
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

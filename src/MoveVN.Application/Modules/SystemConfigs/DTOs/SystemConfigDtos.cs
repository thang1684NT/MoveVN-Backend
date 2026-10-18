namespace MoveVN.Application.Modules.SystemConfigs.DTOs;

public static class SystemConfigKeys
{
    public const string BookingAutoCancelEnabled = "booking_auto_cancel_enabled";
    public const string AutoCancelHours = "auto_cancel_hours";
    public const string OverdueCancelHours = "overdue_cancel_hours";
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
        new(AutoCancelHours, "Background jobs", "Gio cho owner phan hoi", "int", "24", "So gio booking Pending duoc giu truoc khi tu dong tu choi."),
        new(OverdueCancelHours, "Background jobs", "Gio tre nhan xe truoc khi huy", "int", "24", "So gio sau StartDate ma khong check-in thi booking DepositPaid tu dong bi huy."),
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
        new(CheckoutAutoConfirmHours, "Background jobs", "Gio tu dong xac nhan tra xe", "int", "72", "So gio sau khi khach tra xe ma khong co tranh chap thi he thong tu dong xac nhan chủ đã nhận xe."),
        new(SponsorObligationRecording, "Voucher", "Ghi nhan nghia vu tai tro", "bool", "false", "Ghi nhan SponsorObligation (Pending, khong chi tien) trong transaction tao booking khi ap voucher. Mac dinh TAT; bat co nay khong thay the phe duyet nghiep vu D5."),
        new(SponsorSystemSharedEnabled, "Voucher", "Bat voucher SYSTEM/SHARED", "bool", "false", "Cho phep ap dung voucher do san (SYSTEM) hoac chia doi (SHARED). Mac dinh TAT tren moi moi truong; doc lap voi sponsor_obligation_recording_enabled. Chi mo khi da kiem chung dong tien/hoan tien/payout."),
        new(SponsorBudgetTotal, "Voucher", "Ngan sach tai tro toi da (VND)", "decimal", "0", "Tong ngan sach tai tro cua san cho voucher SYSTEM/SHARED trong mot ky. 0 = khong gioi han (dung khi thu nghiem).", 0, 10000000000),
        new(SponsorBudgetPeriodDays, "Voucher", "Do dai ky ngan sach (ngay)", "int", "30", "So ngay cua mot ky ngan sach tai tro; dung de tinh phan da cam ket trong ky hien tai.", 1, 366),
        new(SponsorMaxPerVoucher, "Voucher", "Tran tai tro moi voucher (VND)", "decimal", "0", "So tien san toi da chiu cho mot lan ap voucher SYSTEM/SHARED. 0 = khong gioi han.", 0, 1000000000),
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

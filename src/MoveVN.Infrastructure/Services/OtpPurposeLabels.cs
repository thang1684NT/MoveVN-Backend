namespace MoveVN.Infrastructure.Services;

public static class OtpPurposeLabels
{
    private static readonly Dictionary<string, string> Labels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Register"] = "đăng ký tài khoản",
        ["ForgotPassword"] = "đặt lại mật khẩu",
        ["VerifyEmail"] = "xác minh email",
        ["BankAccountUpdate"] = "cập nhật tài khoản ngân hàng",
        ["ForgotPin"] = "đặt lại mã PIN",
        ["SetupPin"] = "thiết lập mã PIN",
        ["ContractView"] = "xem hợp đồng thuê xe",
        ["ContractSign"] = "xác nhận ký hợp đồng thuê xe",
    };

    public static string GetLabel(string purpose)
        => Labels.TryGetValue(purpose, out var label) ? label : purpose;
}
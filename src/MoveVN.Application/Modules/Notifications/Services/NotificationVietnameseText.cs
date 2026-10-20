using System.Text.RegularExpressions;

namespace MoveVN.Application.Modules.Notifications.Services;

/// <summary>
/// Presents previously saved system templates in Vietnamese without rewriting history or user input.
/// Only exact, known templates for the corresponding notification type are eligible.
/// </summary>
public static class NotificationVietnameseText
{
    private static readonly Regex Placeholder = new(@"\{(\d+)\}", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private sealed record Template(string Type, string LegacyTitle, string Title, string LegacyBody, string Body)
    {
        public Regex Pattern { get; } = BuildPattern(LegacyBody);
    }

    private static readonly Template[] Templates =
    [
        new("Booking", "Booking moi can xu ly", "Booking mới cần xử lý", "{0}: Khach hang vua gui yeu cau dat xe.", "{0}: Khách hàng vừa gửi yêu cầu đặt xe."),
        new("Booking", "Booking da duoc duyet", "Booking đã được duyệt", "{0} da duoc chu xe duyet. Vui long xac nhan tien coc.", "{0} đã được chủ xe duyệt. Vui lòng xác nhận tiền cọc."),
        new("Booking", "Booking da duoc duyet", "Booking đã được duyệt", "{0} da duoc chu xe duyet.", "{0} đã được chủ xe duyệt."),
        new("Booking", "Booking da bi tu choi", "Booking đã bị từ chối", "{0} da bi chu xe tu choi. Ly do: {1}", "{0} đã bị chủ xe từ chối. Lý do: {1}"),
        new("Booking", "Chuyen di da hoan thanh", "Chuyến đi đã hoàn thành", "{0}: Chu xe da xac nhan hoan thanh chuyen di.", "{0}: Chủ xe đã xác nhận hoàn thành chuyến đi."),
        new("Booking", "Hoan thanh booking thanh cong", "Hoàn thành booking thành công", "{0}: Ban da xac nhan hoan thanh chuyen di. Tien trong escrow da duoc quyet toan.", "{0}: Bạn đã xác nhận hoàn thành chuyến đi. Tiền trong escrow đã được quyết toán."),
        new("Booking", "Booking đã tự động bị hủy", "Booking đã tự động bị hủy", "{0}: Khach hang khong thanh toan tien coc dung han. He thong tu dong huy booking.", "{0}: Khách hàng không thanh toán tiền cọc đúng hạn. Hệ thống tự động hủy booking."),
        new("OwnerApplication", "Ho so chu xe da duoc duyet", "Hồ sơ chủ xe đã được duyệt", "Ho so chu xe cua ban da duoc nhan vien duyet. Vui long lam moi dang nhap neu chua thay vai tro moi.", "Hồ sơ chủ xe của bạn đã được nhân viên duyệt. Vui lòng đăng nhập lại nếu chưa thấy vai trò mới."),
        new("OwnerApplication", "Ho so chu xe da duoc duyet", "Hồ sơ chủ xe đã được duyệt", "Ban da tro thanh chu xe tren MoveVN. Vui long lam moi dang nhap neu chua thay vai tro moi.", "Bạn đã trở thành chủ xe trên MoveVN. Vui lòng đăng nhập lại nếu chưa thấy vai trò mới."),
        new("OwnerApplication", "Ho so chu xe bi tu choi", "Hồ sơ chủ xe bị từ chối", "Ho so chu xe cua ban bi tu choi. Ly do: {0}", "Hồ sơ chủ xe của bạn bị từ chối. Lý do: {0}"),
        new("OwnerApplication", "Ho so chu xe can bo sung", "Hồ sơ chủ xe cần bổ sung", "Ho so chu xe cua ban can bo sung thong tin. Ly do: {0}", "Hồ sơ chủ xe của bạn cần bổ sung thông tin. Lý do: {0}"),
        new("OwnerVerification", "CCCD da duoc xac thuc", "CCCD đã được xác thực", "CCCD cua ban da duoc nhan vien xac thuc thanh cong.", "CCCD của bạn đã được nhân viên xác thực thành công."),
        new("OwnerVerification", "CCCD khong dat yeu cau", "CCCD không đạt yêu cầu", "CCCD cua ban chua dat yeu cau xac minh.", "CCCD của bạn chưa đạt yêu cầu xác minh."),
        new("OwnerVerification", "CCCD can bo sung", "CCCD cần bổ sung", "Vui long chup lai anh CCCD ro hon de tiep tuc xac minh.", "Vui lòng chụp lại ảnh CCCD rõ hơn để tiếp tục xác minh."),
        new("OwnerVerification", "Cap nhat xac thuc CCCD", "Cập nhật xác thực CCCD", "Trang thai xac thuc CCCD cua ban da duoc cap nhat.", "Trạng thái xác thực CCCD của bạn đã được cập nhật."),
        new("DriverLicenseVerification", "GPLX da duoc xac minh", "GPLX đã được xác minh", "Giay phep lai xe cua ban da duoc xac minh thanh cong.", "Giấy phép lái xe của bạn đã được xác minh thành công."),
        new("DriverLicenseVerification", "GPLX dang cho kiem tra", "GPLX đang chờ kiểm tra", "Anh GPLX cua ban can nhan vien kiem tra them.", "Ảnh GPLX của bạn cần nhân viên kiểm tra thêm."),
        new("DriverLicenseVerification", "GPLX can bo sung", "GPLX cần bổ sung", "Vui long chup lai anh GPLX ro hon de tiep tuc xac minh.", "Vui lòng chụp lại ảnh GPLX rõ hơn để tiếp tục xác minh."),
        new("DriverLicenseVerification", "GPLX bi tu choi", "GPLX bị từ chối", "Giay phep lai xe cua ban chua dat yeu cau xac minh.", "Giấy phép lái xe của bạn chưa đạt yêu cầu xác minh."),
        new("DriverLicenseVerification", "Xac minh GPLX that bai", "Xác minh GPLX thất bại", "He thong chua the xac minh GPLX. Vui long thu lai sau.", "Hệ thống chưa thể xác minh GPLX. Vui lòng thử lại sau."),
        new("DriverLicenseVerification", "Cap nhat xac minh GPLX", "Cập nhật xác minh GPLX", "Trang thai xac minh GPLX cua ban da duoc cap nhat.", "Trạng thái xác minh GPLX của bạn đã được cập nhật."),
        new("ContractReminder", "Hop dong chua duoc ky", "Hợp đồng chưa được ký", "{0} (phien ban {1}): Hop dong tren booking {2} chua duoc ky day du. Vui long ky truoc luc {3}.", "{0} (phiên bản {1}): Hợp đồng trên booking {2} chưa được ký đầy đủ. Vui lòng ký trước lúc {3}."),
    ];

    public static (string Title, string Body) Present(string type, string title, string body)
    {
        if (type == "Chat" && title.StartsWith("New message from ", StringComparison.Ordinal))
        {
            var name = title["New message from ".Length..];
            return ("Tin nhắn mới từ " + (name == "MoveVN user" ? "Người dùng MoveVN" : name), body);
        }

        var presentedTitle = title;
        foreach (var template in Templates)
        {
            if (template.Type != type || (title != template.LegacyTitle && title != template.Title))
                continue;

            presentedTitle = template.Title;
            var match = template.Pattern.Match(body);
            if (match.Success)
            {
                // MatchEvaluator inserts captures literally, including $, braces, line breaks and diacritics.
                return (presentedTitle, Placeholder.Replace(template.Body,
                    token => match.Groups["p" + token.Groups[1].Value].Value));
            }
        }
        return (presentedTitle, body);
    }

    private static Regex BuildPattern(string template)
    {
        var pattern = new System.Text.StringBuilder(@"\A");
        var cursor = 0;
        foreach (Match token in Placeholder.Matches(template))
        {
            pattern.Append(Regex.Escape(template[cursor..token.Index]));
            pattern.Append("(?<p").Append(token.Groups[1].Value).Append(@">[\s\S]*?)");
            cursor = token.Index + token.Length;
        }
        pattern.Append(Regex.Escape(template[cursor..])).Append(@"\z");
        return new Regex(pattern.ToString(), RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    }
}

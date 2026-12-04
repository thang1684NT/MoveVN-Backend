using System.Globalization;
using System.Reflection;
using MoveVN.Application.Modules.Contracts.DTOs;
using MoveVN.Application.Modules.Contracts.Interfaces;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace MoveVN.Infrastructure.Services;

/// <summary>PDF rendition of the approved MoveVN rental-contract form.</summary>
public sealed class ContractPdfGenerator : IContractPdfGenerator
{
    private static readonly Lazy<byte[]?> MoveVnLogo = new(LoadMoveVnLogo);

    public byte[] GeneratePdf(ContractContentDto content)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        QuestPDF.Settings.UseSystemFonts = true; // the approved Word template uses Calibri

        var snapshot = content.Data ?? new ContractSnapshot();
        var document = Document.Create(root => root.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.MarginTop(56.7f);
            page.MarginBottom(56.7f);
            page.MarginLeft(70.85f);
            page.MarginRight(56.7f);
            page.DefaultTextStyle(style => style.FontFamily("Calibri").FontSize(11).LineHeight(1.35f));

            page.Content().Column(column =>
            {
                Header(column, content, snapshot);
                Parties(column, snapshot);
                Vehicle(column, snapshot);
                Schedule(column, snapshot);
                Pricing(column, snapshot);
                Surcharges(column, snapshot);
                LegalArticles(column);
                Signatures(column, content, snapshot);
            });

            page.Footer().AlignCenter().Text(text =>
            {
                text.DefaultTextStyle(style => style.FontSize(9).FontColor("#6B7280"));
                text.Span("MoveVN - Hợp đồng thuê xe điện tử ");
                text.CurrentPageNumber();
                text.Span(" / ");
                text.TotalPages();
            });
        }));

        using var stream = new MemoryStream();
        document.GeneratePdf(stream);
        return stream.ToArray();
    }

    private static void Header(ColumnDescriptor column, ContractContentDto content, ContractSnapshot s)
    {
        column.Item().Row(row =>
        {
            if (MoveVnLogo.Value is { Length: > 0 } logo)
                row.ConstantItem(110).AlignTop().Image(logo).FitWidth();

            row.RelativeItem().Column(header =>
            {
                header.Item().AlignCenter().Text("CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM").Bold().FontSize(12);
                header.Item().AlignCenter().Text("Độc lập - Tự do - Hạnh phúc").Bold();
                header.Item().PaddingTop(18).AlignCenter().Text("HỢP ĐỒNG THUÊ XE").Bold().FontSize(20);
                header.Item().AlignCenter().Text("MoveVN – Smart Car Rental Management System").FontSize(10);
            });

            row.ConstantItem(110);
        });
        column.Item().PaddingTop(16).Row(row =>
        {
            row.RelativeItem().Column(left =>
            {
                left.Item().Text($"Mã hợp đồng: {content.ContractNumber}");
                left.Item().Text($"Phiên bản: {content.Version}");
            });
            row.RelativeItem().Column(right =>
            {
                right.Item().Text($"Mã booking: {s.BookingCode.OrDash()}");
                right.Item().Text($"Ngày tạo: {Date(content.CreatedAt)}");
            });
        });
        column.Item().PaddingTop(14).Text("Căn cứ Bộ luật Dân sự số 91/2015/QH13; Căn cứ Luật Giao dịch điện tử; Căn cứ nhu cầu và sự thỏa thuận của các bên thông qua nền tảng MoveVN.").Bold();
    }

    private static byte[]? LoadMoveVnLogo()
    {
        const string resourceName = "MoveVN.Infrastructure.Assets.movevn_horizontal_light.png";
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
        if (stream is null)
            return null;

        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    private static void Parties(ColumnDescriptor column, ContractSnapshot s)
    {
        Section(column, "THÔNG TIN CÁC BÊN LIÊN QUAN");
        Heading(column, "Bên Cho Thuê");
        Field(column, "Họ và tên", s.Owner.FullName); Field(column, "Số điện thoại", s.Owner.Phone);
        Field(column, "Email", s.Owner.Email); Field(column, "CCCD", s.Owner.NationalId ?? s.Owner.NationalIdMasked);
        Field(column, "Địa chỉ", s.Owner.Address); Text(column, "Sau đây gọi là Bên Cho Thuê.");
        Heading(column, "Bên Thuê");
        Field(column, "Họ và tên", s.Customer.FullName); Field(column, "Số điện thoại", s.Customer.Phone);
        Field(column, "Email", s.Customer.Email); Field(column, "CCCD", s.Customer.NationalId ?? s.Customer.NationalIdMasked);
        var license = string.IsNullOrWhiteSpace(s.Customer.DriverLicenseNumber) ? null : $"{s.Customer.DriverLicenseClass} {s.Customer.DriverLicenseNumber}".Trim();
        Field(column, "Giấy phép lái xe", license); Text(column, "Sau đây gọi là Bên Thuê.");
        Heading(column, "Nền tảng MoveVN");
        Text(column, "MoveVN – Smart Car Rental Management System");
        Text(column, "MoveVN là nền tảng cung cấp dịch vụ kết nối giữa Bên Cho Thuê và Bên Thuê, hỗ trợ đặt xe, thanh toán, xác thực thông tin, ký kết hợp đồng điện tử, ghi nhận quá trình giao nhận xe và hỗ trợ xử lý tranh chấp.");
    }

    private static void Vehicle(ColumnDescriptor column, ContractSnapshot s)
    {
        Section(column, "ĐIỀU 1. THÔNG TIN PHƯƠNG TIỆN");
        Field(column, "Loại phương tiện", s.Vehicle.VehicleType); Field(column, "Hãng xe", s.Vehicle.Brand);
        Field(column, "Model", s.Vehicle.Model); Field(column, "Phiên bản", s.Vehicle.Variant);
        Field(column, "Biển số", s.Vehicle.LicensePlate); Field(column, "Mã phương tiện trên MoveVN", s.Vehicle.VehicleId.ToString());
        Text(column, "Thông tin phương tiện được lấy từ hồ sơ phương tiện đã đăng ký trên nền tảng MoveVN.");
        Text(column, "Tình trạng thực tế của phương tiện tại thời điểm bàn giao được ghi nhận riêng trong Check-in Record.");
    }

    private static void Schedule(ColumnDescriptor column, ContractSnapshot s)
    {
        Section(column, "ĐIỀU 2. THỜI GIAN VÀ ĐỊA ĐIỂM THUÊ");
        Field(column, "Nhận xe", DateTimeText(s.Schedule.StartDate)); Field(column, "Trả xe dự kiến", DateTimeText(s.Schedule.EndDate));
        Field(column, "Thời lượng thuê", $"{s.Schedule.TotalDays} ngày"); Field(column, "Địa điểm nhận xe", s.Schedule.PickupAddress);
        Field(column, "Địa điểm trả xe", s.Schedule.ReturnAddress);
        Text(column, "Một ngày thuê được tính theo 24 giờ kể từ thời điểm nhận xe. Thời gian thực tế và tình trạng xe khi nhận/trả được ghi nhận tại Check-in/Check-out.");
    }

    private static void Pricing(ColumnDescriptor column, ContractSnapshot s)
    {
        Section(column, "ĐIỀU 3. GIÁ THUÊ, THANH TOÁN VÀ TIỀN ĐẶT CỌC");
        column.Item().Table(table =>
        {
            table.ColumnsDefinition(columns => { columns.RelativeColumn(3); columns.RelativeColumn(2); });
            table.Header(header => { header.Cell().Element(HeaderCell).Text("Khoản mục"); header.Cell().Element(HeaderCell).AlignCenter().Text("Số tiền"); });
            MoneyRow(table, "Giá thuê cơ bản", s.Money.BasePrice);
            MoneyRow(table, "Phí dịch vụ MoveVN", s.Money.PlatformFee);
            MoneyRow(table, "Giảm giá/Voucher", -s.Money.PromotionDiscount);
            table.Cell().Element(BoldCell).Text("Tổng tiền thuê tại thời điểm ký"); table.Cell().Element(BoldCell).Text(Money(s.Money.TotalAmount));
            MoneyRow(table, "Tiền đặt cọc", s.Money.DepositAmount);
            table.Cell().Element(Cell).Text("Tiền thế chấp / cọc bảo đảm");
            table.Cell().Element(Cell).Text(s.Money.SecurityDepositAmount > 0 ? Money(s.Money.SecurityDepositAmount) : "Không yêu cầu");
        });
        if (s.Money.SecurityDepositAmount > 0)
            Text(column, "Tiền thế chấp/cọc bảo đảm được Bên Thuê và Bên Cho Thuê giao nhận, hoàn trả trực tiếp theo thỏa thuận sau khi đối soát. Khoản này tách biệt với tiền đặt cọc booking, không tính vào tổng tiền thuê và không do MoveVN thu giữ.");
        Text(column, "Các khoản phí phát sinh sau thời điểm ký hợp đồng không được tính vào tổng tiền tại thời điểm ký. Các khoản này được xác định sau Check-out dựa trên tình trạng thực tế và chính sách thuê xe.");
    }

    private static void Surcharges(ColumnDescriptor column, ContractSnapshot s)
    {
        Section(column, "ĐIỀU 4. PHÍ PHÁT SINH SAU KHI TRẢ XE");
        Text(column, "Các khoản phí phát sinh chỉ được xác định khi hoàn tất Check-out và đối soát. Tổng phí phát sinh chưa được xác định tại thời điểm ký hợp đồng.");
        column.Item().Table(table =>
        {
            table.ColumnsDefinition(columns => { columns.RelativeColumn(2); columns.RelativeColumn(4); });
            table.Header(header => { header.Cell().Element(HeaderCell).Text("Loại phí phát sinh"); header.Cell().Element(HeaderCell).Text("Cách tính / Mức phí"); });
            var terms = s.SurchargeTerms;
            if (terms.Count == 0)
            {
                SurchargeRow(table, "Phí khác", "Không có khoản phí phát sinh được chốt trước.");
            }
            else foreach (var term in terms) SurchargeRow(table, term.Name, SurchargeDescription(term));
        });
        Text(column, "Nguyên tắc: Tổng phí phát sinh = tổng các khoản phí được xác định sau Check-out. Giá trị này được tạo thành Additional Charge/Phụ phí phát sinh trên hệ thống MoveVN và không làm thay đổi nội dung hợp đồng đã ký.");
    }

    private static void LegalArticles(ColumnDescriptor column)
    {
        Article(column, "ĐIỀU 5. GIAO NHẬN PHƯƠNG TIỆN", "Việc bàn giao phương tiện được thực hiện tại thời gian và địa điểm đã thỏa thuận.", "Tại thời điểm Check-in, hai bên thực hiện kiểm tra và ghi nhận:", "Tình trạng ngoại thất.", "Tình trạng nội thất.", "Số km.", "Mức nhiên liệu hoặc mức pin.", "Phụ kiện đi kèm.", "Các hư hỏng đã có trước khi nhận xe.", "Hình ảnh/video phương tiện.", "Các thông tin này được ghi nhận trong Check-in Record và không phải là một phần của thông tin được xác định trước trong hợp đồng.");
        Article(column, "ĐIỀU 6. QUYỀN VÀ NGHĨA VỤ CỦA BÊN CHO THUÊ", "Bên Cho Thuê có quyền và nghĩa vụ:", "Bàn giao đúng phương tiện đã được xác nhận trong booking.", "Cung cấp thông tin phương tiện chính xác.", "Bàn giao phương tiện theo thời gian và địa điểm đã thỏa thuận.", "Cung cấp các giấy tờ cần thiết liên quan đến phương tiện theo quy định.", "Thông báo cho Bên Thuê các yêu cầu hoặc lưu ý khi sử dụng phương tiện.", "Kiểm tra phương tiện khi Bên Thuê trả xe.", "Cung cấp căn cứ đối với các khoản chi phí phát sinh do Bên Thuê gây ra.", "Hoàn trả tiền đặt cọc hoặc khoản đảm bảo theo thỏa thuận sau khi hoàn tất đối soát.");
        Article(column, "ĐIỀU 7. QUYỀN VÀ NGHĨA VỤ CỦA BÊN THUÊ", "Bên Thuê có quyền và nghĩa vụ:", "Cung cấp thông tin cá nhân và giấy tờ chính xác.", "Thanh toán đầy đủ các khoản tiền theo hợp đồng.", "Nhận và sử dụng đúng phương tiện đã đặt.", "Kiểm tra phương tiện tại thời điểm nhận xe.", "Bảo quản phương tiện trong suốt thời gian thuê.", "Sử dụng phương tiện đúng mục đích và quy định pháp luật.", "Không tự ý sửa chữa hoặc thay đổi phương tiện.", "Thông báo ngay cho Bên Cho Thuê khi phương tiện xảy ra sự cố hoặc tai nạn.", "Trả phương tiện đúng thời gian và địa điểm đã thỏa thuận.", "Thanh toán các khoản chi phí phát sinh thuộc trách nhiệm của mình.");
        Article(column, "ĐIỀU 8. TRẢ XE VÀ ĐỐI SOÁT SAU CHECK-OUT", "Khi trả phương tiện, Bên Cho Thuê và Bên Thuê thực hiện kiểm tra phương tiện.", "Thông tin Check-out có thể bao gồm: thời gian trả xe; số km tại thời điểm trả; mức nhiên liệu/pin; tình trạng ngoại thất; tình trạng nội thất; phụ kiện; hình ảnh/video; các hư hỏng hoặc mất mát phát sinh.", "Thông tin Check-out được lưu thành Check-out Record và được sử dụng để đối chiếu với Check-in Record.");
        Article(column, "ĐIỀU 9. PHÍ PHÁT SINH VÀ BỒI THƯỜNG", "Các khoản phí phát sinh trong quá trình thuê hoặc sau khi trả xe có thể bao gồm: phí trả xe quá thời gian quy định; phí vệ sinh theo chính sách áp dụng; phí thiếu nhiên liệu hoặc pin; phí mất hoặc hư hỏng phụ kiện; chi phí sửa chữa thiệt hại do lỗi của Bên Thuê; phạt giao thông hoặc các nghĩa vụ tài chính phát sinh (xử lý chi tiết tại Điều 10); các khoản phí khác được hai bên xác nhận.", "Mỗi khoản phí phát sinh phải được ghi nhận trên hệ thống MoveVN cùng với lý do và thông tin liên quan.");
        Article(column, "ĐIỀU 10. VI PHẠM GIAO THÔNG VÀ PHẠT NGUỘI", "Mọi hành vi vi phạm pháp luật về trật tự, an toàn giao thông (bao gồm vi phạm bị xử phạt trực tiếp và phạt nguội) phát sinh trong thời gian thuê, tính từ thời điểm nhận xe đến thời điểm trả xe thực tế được ghi nhận trên hệ thống, thuộc trách nhiệm của Bên Thuê.", "Bên Thuê có nghĩa vụ chấp hành quyết định xử phạt, nộp phạt đầy đủ và đúng hạn, đồng thời bồi hoàn cho Bên Cho Thuê mọi chi phí liên quan đã ứng trước (tiền phạt nộp thay, chi phí làm việc với cơ quan chức năng, thiệt hại do phương tiện bị tạm giữ) kèm chứng từ hợp lệ.", "Bên Cho Thuê có trách nhiệm thông báo ngay cho Bên Thuê khi nhận được thông báo phạt nguội hoặc quyết định xử phạt liên quan đến thời gian cho thuê, đồng thời phối hợp đối chiếu thời gian vi phạm với thời gian thuê.", "MoveVN chỉ đóng vai trò trung gian kết nối giữa Bên Cho Thuê và Bên Thuê, không phải chủ phương tiện và không chịu trách nhiệm đối với hành vi vi phạm của Bên Thuê. Khi có yêu cầu hợp lệ từ cơ quan nhà nước có thẩm quyền hoặc để phục vụ giải quyết tranh chấp giữa hai bên, MoveVN sẵn sàng cung cấp các chứng cứ về thời gian thuê được lưu trữ trên hệ thống, bao gồm thông tin booking, hợp đồng điện tử, biên bản check-in/check-out và lịch sử giao dịch, thanh toán, nhằm xác định người điều khiển phương tiện tại thời điểm vi phạm.", "Trường hợp phạt nguội được thông báo sau khi hợp đồng đã kết thúc, các bên vẫn có trách nhiệm phối hợp xử lý theo Điều này; MoveVN hỗ trợ liên lạc giữa các bên và cung cấp hồ sơ khi được yêu cầu hợp lệ.");
        Article(column, "ĐIỀU 11. TAI NẠN, SỰ CỐ VÀ THIỆT HẠI", "Trong trường hợp xảy ra tai nạn hoặc sự cố:", "Bên Thuê phải thông báo cho Bên Cho Thuê trong thời gian sớm nhất.", "Bên Thuê phải cung cấp thông tin và bằng chứng liên quan khi được yêu cầu.", "Không tự ý sửa chữa phương tiện nếu chưa được Bên Cho Thuê đồng ý, trừ trường hợp cần thiết để đảm bảo an toàn.", "Hai bên phối hợp với MoveVN để ghi nhận và xử lý sự cố.", "Trách nhiệm bồi thường được xác định dựa trên nguyên nhân, bằng chứng và các thỏa thuận áp dụng.");
        Article(column, "ĐIỀU 12. HỦY BOOKING VÀ CHẤM DỨT HỢP ĐỒNG", "Hợp đồng có thể được hủy hoặc chấm dứt trong các trường hợp: Bên Thuê hủy booking theo chính sách của MoveVN; Bên Cho Thuê hủy booking theo trường hợp được phép; hai bên thỏa thuận chấm dứt; một bên vi phạm nghiêm trọng nghĩa vụ; phương tiện không thể tiếp tục được sử dụng; trường hợp bất khả kháng; hoặc các trường hợp khác theo quy định pháp luật.", "Việc hoàn tiền, xử lý tiền đặt cọc và các khoản phí liên quan được thực hiện theo chính sách áp dụng cho booking.");
        Article(column, "ĐIỀU 13. GIẢI QUYẾT TRANH CHẤP", "Các bên ưu tiên giải quyết tranh chấp bằng thương lượng. Nếu tranh chấp không thể giải quyết bằng thương lượng, Bên Cho Thuê hoặc Bên Thuê có thể gửi yêu cầu hỗ trợ thông qua nền tảng MoveVN. MoveVN có thể tiếp nhận thông tin, bằng chứng và lịch sử giao dịch để hỗ trợ quá trình xử lý tranh chấp. Việc giải quyết tranh chấp cuối cùng được thực hiện theo thỏa thuận giữa các bên và quy định pháp luật có liên quan.");
        Article(column, "ĐIỀU 14. HỢP ĐỒNG ĐIỆN TỬ", "Hợp đồng được lập và ký dưới hình thức điện tử trên nền tảng MoveVN. Hai bên xác nhận đã đọc, hiểu và đồng ý với nội dung hợp đồng trước khi ký. Hệ thống ghi nhận người ký, thời gian ký, phương thức xác thực và phiên bản hợp đồng.");
        Article(column, "ĐIỀU 15. HIỆU LỰC HỢP ĐỒNG", "Hợp đồng có hiệu lực kể từ thời điểm các bên hoàn tất việc ký điện tử theo quy trình của MoveVN.", "Hợp đồng tiếp tục có hiệu lực trong thời gian thuê và cho đến khi các bên hoàn tất các nghĩa vụ liên quan, bao gồm việc trả xe, đối soát các khoản thanh toán, phí phát sinh và hoàn trả tiền đặt cọc/khoản đảm bảo nếu có.", "Các thông tin Booking, Check-in, Check-out, Payment, Additional Charge và Dispute được lưu trữ riêng trên hệ thống MoveVN và có thể được liên kết với hợp đồng để phục vụ việc thực hiện và đối chiếu hợp đồng.");
    }

    private static void Signatures(ColumnDescriptor column, ContractContentDto content, ContractSnapshot s)
    {
        column.Item().PaddingTop(16).AlignCenter().Text("THÔNG TIN KÝ ĐIỆN TỬ").Bold().FontSize(13);
        column.Item().PaddingTop(8).Row(row =>
        {
            SignatureCell(row.RelativeItem(), "BÊN CHO THUÊ", s.Owner.FullName, content.OwnerSignStatus, content.OwnerSignedAt);
            SignatureCell(row.RelativeItem(), "BÊN THUÊ", s.Customer.FullName, content.CustomerSignStatus, content.CustomerSignedAt);
        });
        column.Item().PaddingTop(12).AlignCenter().Text($"Mã xác thực hợp đồng: {content.VerificationCode.OrDash()}");
    }

    private static void Article(ColumnDescriptor column, string title, params string[] paragraphs)
    {
        Section(column, title);
        foreach (var paragraph in paragraphs)
        {
            var isBullet = paragraph.EndsWith('.') && !paragraph.StartsWith("Hợp đồng") && !paragraph.StartsWith("Các ") && !paragraph.StartsWith("Bên ") && !paragraph.StartsWith("Thông tin") && !paragraph.StartsWith("Trong ") && !paragraph.StartsWith("Việc ") && !paragraph.StartsWith("Một ") && !paragraph.StartsWith("Tại ") && !paragraph.StartsWith("Trách nhiệm") && !paragraph.StartsWith("Không ") && !paragraph.StartsWith("Mỗi ");
            column.Item().PaddingBottom(3).PaddingLeft(isBullet ? 14 : 0).Text(isBullet ? $"• {paragraph}" : paragraph);
        }
    }

    private static void Section(ColumnDescriptor column, string title) => column.Item().PaddingTop(14).PaddingBottom(5).Text(title).Bold().FontSize(13);
    private static void Heading(ColumnDescriptor column, string title) => column.Item().PaddingTop(7).PaddingBottom(3).Text(title).Bold();
    private static void Text(ColumnDescriptor column, string text) => column.Item().PaddingBottom(3).Text(text);
    private static void Field(ColumnDescriptor column, string label, string? value) => column.Item().PaddingBottom(2).Text(text => { text.Span($"{label}: ").Bold(); text.Span(value.OrDash()); });
    private static IContainer Cell(IContainer c) => c.Border(1).BorderColor(Colors.Black).Padding(6);
    private static IContainer HeaderCell(IContainer c) => Cell(c).DefaultTextStyle(style => style.Bold()).AlignCenter();
    private static IContainer BoldCell(IContainer c) => Cell(c).DefaultTextStyle(style => style.Bold());
    private static void MoneyRow(TableDescriptor table, string label, decimal amount) { table.Cell().Element(Cell).Text(label); table.Cell().Element(Cell).Text(Money(amount)); }
    private static void SurchargeRow(TableDescriptor table, string name, string description) { table.Cell().Element(Cell).Text(name); table.Cell().Element(Cell).Text(description); }
    private static void SignatureCell(IContainer cell, string title, string? fullName, string status, DateTime? signedAt) => cell.Padding(8).Column(column => { column.Item().AlignCenter().Text(title).Bold(); column.Item().AlignCenter().Text(status == "Signed" ? "(Đã ký điện tử)" : "(Chưa ký)"); column.Item().PaddingTop(10).Text($"Họ tên: {fullName.OrDash()}"); column.Item().Text($"Thời gian ký: {(signedAt.HasValue ? DateTimeText(signedAt.Value) : "-")}"); column.Item().Text(text => { text.Span("Trạng thái: "); if (status == "Signed") text.Span("ĐÃ KÝ").Bold().FontColor("#047857"); else text.Span("CHƯA KÝ"); }); });
    private static string SurchargeDescription(ContractSurchargeTerm term) => !string.IsNullOrWhiteSpace(term.Description) ? term.Description : $"{Money(term.UnitPrice)}{(term.CalculationMethod == "PerHour" ? "/giờ" : term.CalculationMethod == "PerKm" ? "/km" : string.Empty)}{(term.LateDayThresholdHours.HasValue ? $"; nếu vượt {term.LateDayThresholdHours} giờ thì tính thêm 01 ngày thuê theo chính sách" : string.Empty)}";
    private static string Money(decimal value) => value.ToString("N0", CultureInfo.GetCultureInfo("vi-VN")) + " VNĐ";
    private static string Date(DateTime value) => value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
    private static string DateTimeText(DateTime value) => value.ToString("HH:mm, dd/MM/yyyy", CultureInfo.InvariantCulture);
}

internal static class ContractPdfStringExtensions
{
    public static string OrDash(this string? value) => string.IsNullOrWhiteSpace(value) ? "-" : value;
}

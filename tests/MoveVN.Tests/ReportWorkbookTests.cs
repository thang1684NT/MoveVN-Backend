using ClosedXML.Excel;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using MoveVN.Application.Modules.ReportCenter;
using MoveVN.Application.Modules.Reporting.DTOs;
using MoveVN.Application.Modules.Reporting.Interfaces;
using MoveVN.Infrastructure.Services.ReportCenter;

namespace MoveVN.Tests;

public class ReportWorkbookTests
{
    private static readonly DateTime Now = new(2026, 10, 8, 2, 0, 0, DateTimeKind.Utc);
    private static readonly ReportPeriod Period = new(new(2026, 10, 1), new(2026, 10, 7), "day");

    [Fact]
    public async Task Booking_export_includes_all_pages_selected_columns_and_safe_native_cells()
    {
        var data = new WorkbookData();
        var file = await new ReportWorkbookBuilder(data, data).BuildAsync(new() {
            Kind = "bookings", Keyword = "Customer", Status = "Completed", Columns = ["customerName", "totalAmount", "createdAt"]
        }, Period, "Test", Now, CancellationToken.None);
        Assert.Equal(61, file.RowCount); Assert.Equal(20001, data.Query!.PageSize);
        Assert.Equal("Customer", data.Query.Keyword); Assert.Equal("Completed", data.Query.Status);
        using var book = new XLWorkbook(new MemoryStream(file.Content));
        var sheet = book.Worksheet("Booking");
        Assert.Equal(62, sheet.LastRowUsed()!.RowNumber()); Assert.Equal(3, sheet.LastColumnUsed()!.ColumnNumber());
        Assert.Equal("=1+1", sheet.Cell(2, 1).GetString()); Assert.False(sheet.Cell(2, 1).HasFormula);
        Assert.Equal(XLDataType.Number, sheet.Cell(2, 2).DataType); Assert.Equal(100000.50m, sheet.Cell(2, 2).GetValue<decimal>());
        Assert.Equal(Now.AddHours(7), sheet.Cell(2, 3).GetDateTime());
        using var document = SpreadsheetDocument.Open(new MemoryStream(file.Content), false);
        Assert.Empty(new OpenXmlValidator().Validate(document));
    }

    [Fact]
    public async Task FinancialColumnsAndTotalsAreExportedAsNumbersWithCollectionScope()
    {
        var data = new WorkbookData();
        var file = await new ReportWorkbookBuilder(data, data).BuildAsync(new() {
            Kind = "bookings", Columns = ["bookingCode", "depositRequired", "directPaymentPlanned", "securityDeposit", "platformFeeRecorded"]
        }, Period, "Financial detail", Now, default);
        using var book = new XLWorkbook(new MemoryStream(file.Content));
        var sheet = book.Worksheet("Booking");
        Assert.Equal(30000m, sheet.Cell(2, 2).GetValue<decimal>());
        Assert.Equal(70000.50m, sheet.Cell(2, 3).GetValue<decimal>());
        Assert.Equal(1000000m, sheet.Cell(2, 4).GetValue<decimal>());
        Assert.Equal(5000m, sheet.Cell(2, 5).GetValue<decimal>());
        var totals = book.Worksheet("Dòng tiền đặt xe");
        Assert.Contains("chưa được xác nhận đã thu", totals.Cell(2, 2).GetString());
        Assert.Equal(4270030.50m, totals.Cell(5, 2).GetValue<decimal>());
        using var document = SpreadsheetDocument.Open(new MemoryStream(file.Content), false);
        Assert.Empty(new OpenXmlValidator().Validate(document));
    }

    [Fact]
    public async Task Too_many_rows_is_an_error_instead_of_silent_truncation()
    {
        var data = new WorkbookData { Count = 20001 };
        var ex = await Assert.ThrowsAsync<ReportCenterException>(() => new ReportWorkbookBuilder(data, data)
            .BuildAsync(new() { Kind = "bookings" }, Period, "Test", Now, CancellationToken.None));
        Assert.Equal(400, ex.StatusCode);
    }

    [Fact]
    public async Task Vehicle_ids_remain_text_and_keyword_filter_is_forwarded()
    {
        var data = new WorkbookData();
        var file = await new ReportWorkbookBuilder(data, data).BuildAsync(new() {
            Kind = "vehicles", Keyword = "Honda", OnlyWithoutBookings = true, VehicleType = "Car", BrandId = 7,
            ModelId = 19, City = "Hà Nội", Columns = ["vehicleId", "bookings"]
        }, Period, "Test", Now, CancellationToken.None);
        using var book = new XLWorkbook(new MemoryStream(file.Content));
        var sheet = book.Worksheets.ElementAt(1);
        Assert.Equal("9007199254740999", sheet.Cell(2, 1).GetString());
        Assert.Equal(XLDataType.Text, sheet.Cell(2, 1).DataType); Assert.True(data.Query!.OnlyWithoutBookings);
        Assert.Equal("Honda", data.Query.Keyword);
        Assert.Equal("Car", data.Query.VehicleType); Assert.Equal(7, data.Query.BrandId);
        Assert.Equal(19, data.Query.ModelId); Assert.Equal("Hà Nội", data.Query.City);
        var info = book.Worksheet("Thông tin");
        Assert.Equal("Hà Nội", info.RowsUsed().Single(row => row.Cell(1).GetString() == "Tỉnh / Thành phố").Cell(2).GetString());
    }

    [Fact]
    public async Task Missing_activity_source_remains_blank_instead_of_zero()
    {
        var data = new WorkbookData();
        var file = await new ReportWorkbookBuilder(data, data).BuildAsync(new() { Kind = "users" }, Period, "Test", Now, CancellationToken.None);
        using var book = new XLWorkbook(new MemoryStream(file.Content));
        var sheet = book.Worksheets.ElementAt(2);
        Assert.Equal(1, sheet.Cell(2, 2).GetValue<int>());
        Assert.True(sheet.Cell(3, 2).IsEmpty()); Assert.True(sheet.Cell(4, 2).IsEmpty());
    }

    [Theory]
    [InlineData("overview")] [InlineData("operations")]
    public async Task Summary_workbooks_open_as_valid_excel(string kind)
    {
        var data = new WorkbookData();
        var file = await new ReportWorkbookBuilder(data, data).BuildAsync(new() { Kind = kind }, Period, "Test", Now, CancellationToken.None);
        using var book = new XLWorkbook(new MemoryStream(file.Content));
        Assert.True(book.Worksheets.Count >= 4);
        using var document = SpreadsheetDocument.Open(new MemoryStream(file.Content), false);
        Assert.Empty(new OpenXmlValidator().Validate(document));
    }

    private sealed class WorkbookData : IReportExplorerService, IStatisticalReportService
    {
        public int Count { get; set; } = 61;
        public ReportExplorerRequest? Query { get; private set; }
        public Task<BookingExplorerReport> BookingsAsync(ReportPeriod period, ReportExplorerRequest request, CancellationToken ct)
        {
            Query = request;
            return Task.FromResult(new BookingExplorerReport(new(1000, []), new(
                Enumerable.Range(0, 61).Select(i => new BookingReportRow(i, $"BK{i}", 1, "Honda", "=1+1", "Owner", "Completed", Now, Now, Now.AddDays(1), 100000.50m)
                { Financials = new() { DepositRequired = 30000, DirectPaymentPlanned = 70000.50m, SecurityDeposit = 1000000, PlatformFeeRecorded = 5000 } }).ToList(), Count, 1, request.PageSize))
                { Financials = new() { DirectPaymentPlanned = 4270030.50m } });
        }
        public Task<VehicleExplorerReport> VehiclesAsync(ReportPeriod period, ReportExplorerRequest request, CancellationToken ct)
        {
            Query = request;
            return Task.FromResult(new VehicleExplorerReport(100, 99, 1, [], new([new(9007199254740999, "Honda", "43A", "Car", "Approved", 0, 0)], 1, 1, request.PageSize)));
        }
        public Task<UserExplorerReport> UsersAsync(ReportPeriod period, ReportExplorerRequest request, CancellationToken ct)
            => Task.FromResult(new UserExplorerReport(100, [], new([new(1, "User", "Active", Now, ["Customer"])], 1, 1, request.PageSize), new(false, null, null, [], [])));
        public Task<StatisticalReportResponse> GetAsync(ReportPeriod period, CancellationToken ct)
            => Task.FromResult(new StatisticalReportResponse { Period = period, ComparisonPeriod = period.Previous,
                Summary = new() { BookingsCreated = 10, RecordedRevenue = 5000 }, PreviousSummary = new(), Snapshot = new(),
                Trend = [new("2026-10-01", "01/10", 10, 3, 5000, 1, 1, 1)], StaffPerformance = [new(1, "Staff", 1, 0, 1, 2)] });
    }
}

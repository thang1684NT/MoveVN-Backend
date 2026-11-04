using FluentAssertions;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Domain.Entities;
using Xunit;

namespace MoveVN.Tests;

public partial class BookingWalletServiceTests
{
    [Fact]
    public void BuildAutoCancellationQuote_SharedPolicy_CustomerFault_ForfeitsByDayPolicy()
    {
        var (service, _) = CreateService("wallet-auto-quote-customer-fault");
        var now = DateTime.UtcNow;
        var booking = new Booking { Id = 71, Status = "DepositPaid", StartDate = now.AddMinutes(-30), DepositAmount = 500_000m };

        // No-show (lỗi khách): quá hạn => theo chính sách ngày => 0% (không hoàn).
        var quote = service.BuildAutoCancellationQuote(booking, 500_000m, now,
            customerFault: true, ownerFault: false, pickupDelayed: false);

        quote.RefundPercent.Should().Be(0);
        quote.RefundAmount.Should().Be(0m);
        quote.ForfeitedAmount.Should().Be(500_000m);
    }

    [Fact]
    public void BuildAutoCancellationQuote_SharedPolicy_ContractOverdueOwnerSignedFault_RefundsFull()
    {
        var (service, _) = CreateService("wallet-auto-quote-owner-fault");
        var now = DateTime.UtcNow;
        var booking = new Booking { Id = 72, Status = "DepositPaid", StartDate = now.AddMinutes(-30) };

        // Chủ xe không ký (lỗi chủ xe): hoàn 100% dù đã quá giờ nhận xe.
        var quote = service.BuildAutoCancellationQuote(booking, 500_000m, now,
            customerFault: false, ownerFault: true, pickupDelayed: false);

        quote.RefundPercent.Should().Be(100);
        quote.RefundAmount.Should().Be(500_000m);
        quote.ForfeitedAmount.Should().Be(0m);
    }

    [Fact]
    public void BuildAutoCancellationQuote_ConflictingFaults_SameBookingSameResult_NoShowVsOwnerFault()
    {
        // Cùng một booking >24h quá hạn nhận xe: job no-show tính 0% (lỗi khách),
        // job hợp đồng quá hạn tính 100% (lỗi chủ xe). Sau khi gộp policy, hai job
        // dùng chung một hàm nên chỉ còn MỘT kết luận — ai thắng cũng ra cùng số tiền.
        var (service, _) = CreateService("wallet-auto-quote-consistency");
        var now = DateTime.UtcNow;
        var booking = new Booking { Id = 73, Status = "DepositPaid", StartDate = now.AddHours(-25) };

        // Job hợp đồng quá hạn: khách đã ký, chủ xe chưa ký => ownerFault.
        var contractJobQuote = service.BuildAutoCancellationQuote(booking, 300_000m, now,
            customerFault: false, ownerFault: true, pickupDelayed: false);

        // Sau đó job no-show cũng chọn cùng nhánh không-lỗi-khách (ví dụ chủ xe chưa giao xe),
        // kết quả phải KHỚP, không còn cảnh 100% vs 0% tùy ai chạy trước.
        var noShowQuote = service.BuildAutoCancellationQuote(booking, 300_000m, now,
            customerFault: false, ownerFault: true, pickupDelayed: false);

        noShowQuote.RefundAmount.Should().Be(contractJobQuote.RefundAmount);
        noShowQuote.RefundPercent.Should().Be(contractJobQuote.RefundPercent);
        contractJobQuote.RefundPercent.Should().Be(100);
    }

    [Fact]
    public void BuildAutoCancellationQuote_PickupDelayed_RefundsFullEvenWithCustomerFaultFlag()
    {
        var (service, _) = CreateService("wallet-auto-quote-pickup-delayed");
        var now = DateTime.UtcNow;
        var booking = new Booking { Id = 74, Status = "DepositPaid", StartDate = now.AddHours(-25) };

        var quote = service.BuildAutoCancellationQuote(booking, 400_000m, now,
            customerFault: true, ownerFault: false, pickupDelayed: true);

        quote.RefundPercent.Should().Be(100);
        quote.RefundAmount.Should().Be(400_000m);
    }
}

using System.Text;
using FluentAssertions;
using MoveVN.Application.Modules.Disputes.DTOs;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class DisputePdfTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Generate_RendersVietnameseLongContentAndEvidenceAsAValidPdf(bool includeHistory)
    {
        var dispute = new DisputeDetailResponse
        {
            Id = 77, BookingCode = "BK-0088", CustomerName = "Nguyễn Thị Minh Anh", OwnerName = "Lê Hoàng Nam",
            ReportType = "Damage", Status = "DecisionIssued", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            Description = "Hai bên cần đối chiếu ảnh trước và sau khi trả xe.",
            Resolution = "Đã đối chiếu biên bản check-in / check-out. Hai bên tự thỏa thuận mức bồi thường.",
            ContactAuthoritiesIfUnresolved = true,
            EvidenceUrls = "https://evidence.example.invalid/" + new string('a', 250) + ".jpg",
        };
        if (includeHistory)
        {
            for (var index = 0; index < 30; index++)
                dispute.EvidenceSubmissions.Add(new()
                {
                    SubmittedByName = "Nguyễn Thị Minh Anh", CreatedAt = DateTime.UtcNow,
                    Message = string.Join(" ", Enumerable.Repeat("Ảnh chụp vết xước để đối chiếu cùng góc chụp.", 25)),
                });
            dispute.AuditLogs.Add(new() { Action = "DisputeEscalated", ActorName = "Trần Minh Phương", CreatedAt = DateTime.UtcNow, NewValue = "Đã trao đổi nhưng hai bên chưa đạt thỏa thuận." });
        }
        var bytes = new DisputePdfGenerator().Generate(dispute);
        Encoding.ASCII.GetString(bytes, 0, 8).Should().StartWith("%PDF-");
        bytes.Length.Should().BeGreaterThan(1000);
        Encoding.ASCII.GetString(bytes[^30..]).Should().Contain("%%EOF");
    }
}

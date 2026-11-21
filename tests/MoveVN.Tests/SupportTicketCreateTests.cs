using FluentAssertions;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.SupportTickets.DTOs;
using MoveVN.Application.Modules.SupportTickets.Interfaces;
using MoveVN.Application.Modules.SupportTickets.Services;
using MoveVN.Application.Modules.SupportTickets.Validators;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

public class SupportTicketCreateTests
{
    private sealed class FakeSupportTicketRepository : ISupportTicketRepository
    {
        public Booking? Booking { get; set; }
        public Task<Booking?> GetBookingAsync(long id, CancellationToken ct = default) => Task.FromResult(Booking?.Id == id ? Booking : null);
        public Task<SupportTicket?> GetOpenForBookingAsync(long bookingId, long userId, CancellationToken ct = default) => Task.FromResult(Tickets.FirstOrDefault(t => t.BookingId == bookingId && t.UserId == userId && (t.Status == "Open" || t.Status == "InProgress")));
        public List<SupportTicket> Tickets { get; } = [];
        public List<TicketMessage> Messages { get; } = [];
        public List<long> StaffIds { get; set; } = [11, 12];
        public bool ReturnDetail { get; set; } = true;
        public int SaveChangesCallCount { get; private set; }

        public Task AddAsync(SupportTicket ticket, CancellationToken cancellationToken = default)
        {
            ticket.Id = ticket.Id == 0 ? Tickets.Count + 1 : ticket.Id;
            Tickets.Add(ticket);
            return Task.CompletedTask;
        }

        public Task AddMessageAsync(TicketMessage message, CancellationToken cancellationToken = default)
        {
            message.Id = message.Id == 0 ? Messages.Count + 1 : message.Id;
            Messages.Add(message);
            return Task.CompletedTask;
        }

        public Task<SupportTicketDetailResponse?> GetDetailByIdAsync(long id, CancellationToken cancellationToken = default)
        {
            if (!ReturnDetail) return Task.FromResult<SupportTicketDetailResponse?>(null);
            var ticket = Tickets.FirstOrDefault(x => x.Id == id);
            if (ticket is null) return Task.FromResult<SupportTicketDetailResponse?>(null);
            return Task.FromResult<SupportTicketDetailResponse?>(new SupportTicketDetailResponse
            {
                Id = ticket.Id,
                UserId = ticket.UserId,
                CustomerName = "Customer One",
                TicketNumber = ticket.TicketNumber,
                Category = ticket.Category,
                Subject = ticket.Subject,
                Status = ticket.Status,
                Priority = ticket.Priority,
                MessageCount = Messages.Count(x => x.TicketId == ticket.Id),
                CreatedAt = ticket.CreatedAt,
                Messages = Messages.Where(x => x.TicketId == ticket.Id).Select(x => new TicketMessageResponse
                {
                    Id = x.Id,
                    TicketId = x.TicketId,
                    SenderId = x.SenderId,
                    SenderName = "Customer One",
                    Message = x.Message,
                    AttachmentUrls = x.AttachmentUrls,
                    CreatedAt = x.CreatedAt
                }).ToList()
            });
        }

        public Task<List<long>> GetStaffAndAdminUserIdsAsync(CancellationToken cancellationToken = default) => Task.FromResult(StaffIds);
        public Task SaveChangesAsync(CancellationToken cancellationToken = default) { SaveChangesCallCount++; return Task.CompletedTask; }
        public Task<SupportTicket?> GetByIdAsync(long id, CancellationToken cancellationToken = default) => Task.FromResult(Tickets.FirstOrDefault(t => t.Id == id));
        public Task<(List<SupportTicketListItem> Items, int TotalCount)> GetUserTicketsAsync(long userId, SupportTicketListRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<(List<SupportTicketListItem> Items, int TotalCount)> GetStaffTicketsAsync(SupportTicketListRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public void Update(SupportTicket ticket) { }
    }

    private sealed class CapturingNotificationService : INotificationService
    {
        public List<CreateNotificationRequest> Created { get; } = [];
        public Task<NotificationResponse> CreateAsync(CreateNotificationRequest request, CancellationToken cancellationToken = default)
        {
            Created.Add(request);
            return Task.FromResult(new NotificationResponse());
        }
        public Task<PagedResult<NotificationResponse>> GetMineAsync(bool? unreadOnly, int page, int pageSize, CancellationToken cancellationToken = default, string? lang = null, string? category = null) => throw new NotImplementedException();
        public Task<NotificationUnreadCountResponse> GetUnreadCountAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<NotificationResponse> MarkAsReadAsync(long id, CancellationToken cancellationToken = default, string? lang = null) => throw new NotImplementedException();
        public Task<MarkAllNotificationsReadResponse> MarkAllAsReadAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<BroadcastNotificationResponse> BroadcastAsync(BroadcastNotificationRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class NoopCloudinaryService : ICloudinaryService
    {
        public Task<CloudinaryUploadResult> UploadAsync(Stream fileStream, string fileName, string folder, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<CloudinaryUploadResult> UploadWithPublicIdAsync(Stream fileStream, string fileName, string publicId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<string> GetSignedUrlAsync(string publicId, int expiryMinutes = 60) => throw new NotImplementedException();
        public Task DeleteAsync(string publicId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class Fixture
    {
        public FakeSupportTicketRepository Repository { get; } = new();
        public CapturingNotificationService Notifications { get; } = new();
        public SupportTicketService Service { get; }
        public Fixture() => Service = new SupportTicketService(Repository, Notifications, new NoopCloudinaryService());
    }

    [Theory]
    [InlineData(42)]
    [InlineData(43)]
    public async Task BookingSupport_AllowsOnlyParticipants_ReusesOpenThreadAndRetainsNewEvidence(long sender)
    {
        var fx = new Fixture();
        fx.Repository.Booking = new Booking { Id = 100, BookingCode = "BK100", CustomerId = 42, OwnerId = 43 };
        var request = ValidRequest(); request.BookingId = 100;
        var first = await fx.Service.CreateAsync(request, sender);
        await fx.Service.CreateAsync(request, sender);
        fx.Repository.Tickets.Should().ContainSingle();
        fx.Repository.Messages.Should().ContainSingle();
        request.Message = "Additional evidence";
        request.AttachmentUrls = "https://img.test/new.png";
        var latest = await fx.Service.CreateAsync(request, sender);
        latest.Id.Should().Be(first.Id);
        latest.Messages.Should().HaveCount(2);
        latest.Messages.Last().AttachmentUrls.Should().Be(request.AttachmentUrls);
        fx.Repository.Tickets.Single().Category.Should().Be("Booking");
        var outsider = () => fx.Service.CreateAsync(request, 999);
        await outsider.Should().ThrowAsync<AppException>();
        fx.Repository.Tickets.Should().ContainSingle();
    }

    private static CreateSupportTicketRequest ValidRequest() => new()
    {
        Category = " Payment ",
        Subject = " Refund issue ",
        Message = " I need help ",
        Priority = "High",
        AttachmentUrls = " https://img.test/a.png "
    };

    [Fact]
    public async Task UTCID01_CreateSupportTicket_WithValidInput_CreatesTicketMessageAndNotifiesStaff()
    {
        var fx = new Fixture();
        var result = await fx.Service.CreateAsync(ValidRequest(), 42);
        result.Category.Should().Be("Payment");
        result.Subject.Should().Be("Refund issue");
        result.Status.Should().Be("Open");
        result.Priority.Should().Be("High");
        result.Messages.Should().ContainSingle().Which.Message.Should().Be("I need help");
        fx.Repository.SaveChangesCallCount.Should().Be(2);
        fx.Notifications.Created.Select(x => x.UserId).Should().BeEquivalentTo([11, 12]);
    }

    [Fact]
    public async Task UTCID02_CreateSupportTicket_WithEmptyPriority_DefaultsToNormalInService()
    {
        var fx = new Fixture();
        var request = ValidRequest();
        request.Priority = "";
        var result = await fx.Service.CreateAsync(request, 42);
        result.Priority.Should().Be("Normal");
    }

    [Fact]
    public async Task UTCID03_CreateSupportTicket_WithCaseInsensitivePriority_NormalizesAllowedPriority()
    {
        var fx = new Fixture();
        var request = ValidRequest();
        request.Priority = " urgent ";
        var result = await fx.Service.CreateAsync(request, 42);
        result.Priority.Should().Be("Urgent");
    }

    [Fact]
    public async Task UTCID04_CreateSupportTicket_WithInvalidPriority_DefaultsToNormalInService()
    {
        var fx = new Fixture();
        var request = ValidRequest();
        request.Priority = "Critical";
        var result = await fx.Service.CreateAsync(request, 42);
        result.Priority.Should().Be("Normal");
    }

    [Theory]
    [InlineData("Low")]
    [InlineData("Normal")]
    [InlineData("High")]
    [InlineData("Urgent")]
    public async Task UTCID16_CreateSupportTicket_WithEachSupportedPriority_PreservesPriority(string priority)
    {
        var fx = new Fixture();
        var request = ValidRequest();
        request.Priority = priority;

        var result = await fx.Service.CreateAsync(request, 42);

        result.Priority.Should().Be(priority);
    }

    [Fact]
    public async Task UTCID05_CreateSupportTicket_WithBlankAttachmentUrls_StoresNull()
    {
        var fx = new Fixture();
        var request = ValidRequest();
        request.AttachmentUrls = "   ";
        await fx.Service.CreateAsync(request, 42);
        fx.Repository.Messages.Single().AttachmentUrls.Should().BeNull();
    }

    [Fact]
    public async Task UTCID06_CreateSupportTicket_WhenNoStaffOrAdminExists_CreatesTicketWithoutNotifications()
    {
        var fx = new Fixture();
        fx.Repository.StaffIds = [];
        var result = await fx.Service.CreateAsync(ValidRequest(), 42);
        result.Status.Should().Be("Open");
        fx.Notifications.Created.Should().BeEmpty();
    }

    [Fact]
    public async Task UTCID07_CreateSupportTicket_WhenDetailLookupReturnsNull_ThrowsNotFoundAfterCreateFlow()
    {
        var fx = new Fixture();
        fx.Repository.ReturnDetail = false;
        await Assert.ThrowsAsync<NotFoundException>(() => fx.Service.CreateAsync(ValidRequest(), 42));
        fx.Repository.Tickets.Should().ContainSingle();
        fx.Repository.Messages.Should().ContainSingle();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void UTCID08_CreateSupportTicketValidator_WhenCategoryEmpty_Fails(string category)
    {
        var request = ValidRequest();
        request.Category = category;
        new CreateSupportTicketRequestValidator().Validate(request).IsValid.Should().BeFalse();
    }

    [Fact]
    public void UTCID09_CreateSupportTicketValidator_WhenCategoryAboveMaxLength_Fails()
    {
        var request = ValidRequest();
        request.Category = new string('A', 81);
        new CreateSupportTicketRequestValidator().Validate(request).IsValid.Should().BeFalse();
    }

    [Fact]
    public void UTCID10_CreateSupportTicketValidator_WhenSubjectEmpty_Fails()
    {
        var request = ValidRequest();
        request.Subject = "";
        new CreateSupportTicketRequestValidator().Validate(request).IsValid.Should().BeFalse();
    }

    [Fact]
    public void UTCID11_CreateSupportTicketValidator_WhenSubjectAboveMaxLength_Fails()
    {
        var request = ValidRequest();
        request.Subject = new string('S', 201);
        new CreateSupportTicketRequestValidator().Validate(request).IsValid.Should().BeFalse();
    }

    [Fact]
    public void UTCID12_CreateSupportTicketValidator_WhenMessageEmpty_Fails()
    {
        var request = ValidRequest();
        request.Message = "";
        new CreateSupportTicketRequestValidator().Validate(request).IsValid.Should().BeFalse();
    }

    [Fact]
    public void UTCID13_CreateSupportTicketValidator_WhenMessageAboveMaxLength_Fails()
    {
        var request = ValidRequest();
        request.Message = new string('M', 4001);
        new CreateSupportTicketRequestValidator().Validate(request).IsValid.Should().BeFalse();
    }

    [Fact]
    public void UTCID14_CreateSupportTicketValidator_WhenPriorityInvalid_Fails()
    {
        var request = ValidRequest();
        request.Priority = "Critical";
        new CreateSupportTicketRequestValidator().Validate(request).IsValid.Should().BeFalse();
    }

    [Fact]
    public void UTCID15_CreateSupportTicketValidator_WhenAttachmentUrlsAboveMaxLength_Fails()
    {
        var request = ValidRequest();
        request.AttachmentUrls = new string('U', 4001);
        new CreateSupportTicketRequestValidator().Validate(request).IsValid.Should().BeFalse();
    }
}

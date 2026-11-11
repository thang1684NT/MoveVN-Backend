using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Contracts.DTOs;
using MoveVN.Application.Modules.Contracts.Interfaces;
using MoveVN.Application.Modules.Contracts.Services;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;
using MoveVN.Infrastructure.Persistence.Repositories.Contracts;
using Xunit;

namespace MoveVN.Tests;

public partial class ContractServiceTests
{
    private static ExtensionRequestService CreateExtensionRequestService(
        AppDbContext context,
        IContractService contractService,
        FakeNotificationService notifications,
        FakeEmailSender email)
        => new(
            new ExtensionRequestRepository(context),
            new BookingRepository(context),
            new ContractRepository(context),
            contractService,
            notifications,
            email);

    private static async Task<(Contract Contract, ExtensionRequestResponse Request, int EmailsBeforeRequest)> CreatePendingRequestAsync(
        AppDbContext context,
        ContractService contractService,
        FakeNotificationService notifications,
        FakeEmailSender email,
        int additionalDays = 2)
    {
        var contract = await contractService.CreateAsync(BookingId, OwnerId);
        contract.Status = ContractStatus.Active;
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        await PreparePaidBookingForExtensionAsync(context);

        var emailsBeforeRequest = email.NotificationCount;
        var service = CreateExtensionRequestService(context, contractService, notifications, email);
        var request = await service.CreateAsync(BookingId, additionalDays, null, CustomerId);
        return (contract, request, emailsBeforeRequest);
    }

    private sealed class FakeContractService : IContractService
    {
        public Func<Contract>? CreateExtensionResult { get; set; }

        public Task<Contract> CreateExtensionAsync(long previousContractId, int additionalDays, long createdBy, CancellationToken cancellationToken = default)
            => Task.FromResult(CreateExtensionResult!());
        public Task<Contract> CreateAsync(long bookingId, long createdBy, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> CancelPendingExtensionAsync(long contractId, string? reason, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> CancelPendingExtensionForBookingAsync(long bookingId, string? reason, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task SendForSigningAsync(long contractId, long senderId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task SendViewOtpAsync(long contractId, long userId, string? ipAddress, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ContractContentDto> VerifyViewOtpAsync(long contractId, long userId, string otp, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ContractContentDto> VerifyViewPinAsync(long contractId, long userId, string pinCode, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ContractContentDto> GetContentWithGrantAsync(long contractId, long userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task EnsureViewGrantedAsync(long contractId, long userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task SendSignOtpAsync(long contractId, long userId, string? ipAddress, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task VerifySignOtpAsync(long contractId, long userId, string otp, string? ipAddress = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ContractContentDto> GetContentAsync(long contractId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<byte[]> ExportPdfAsync(long contractId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Contract?> GetByIdAsync(long id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<List<Contract>> GetByBookingAsync(long bookingId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasActiveContractAsync(long bookingId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CancelLiveForBookingAsync(long bookingId, string reason, long? cancelledBy, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CompleteLiveForBookingAsync(long bookingId, long? completedBy, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CancelContractAsync(long contractId, long cancelledBy, string reason, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    [Fact]
    public async Task ExtensionRequest_Create_Rejects_WhenBookingNotDepositPaidOrInProgress()
    {
        var (context, contractService, _, email, notifications, _) = CreateService("Approved");
        var service = CreateExtensionRequestService(context, contractService, notifications, email);

        var act = async () => await service.CreateAsync(BookingId, 2, null, CustomerId);

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("đặt cọc"));
    }

    [Fact]
    public async Task ExtensionRequest_Create_Rejects_WhenNotBookingCustomer()
    {
        var (context, contractService, _, email, notifications, _) = CreateService("DepositPaid");
        var service = CreateExtensionRequestService(context, contractService, notifications, email);

        var act = async () => await service.CreateAsync(BookingId, 2, null, 999);

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("Chỉ khách thuê"));
    }

    [Fact]
    public async Task ExtensionRequest_Create_Rejects_WhenNoContract()
    {
        var (context, contractService, _, email, notifications, _) = CreateService("DepositPaid");
        var service = CreateExtensionRequestService(context, contractService, notifications, email);

        var act = async () => await service.CreateAsync(BookingId, 2, null, CustomerId);

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("chưa có hợp đồng"));
    }

    [Fact]
    public async Task ExtensionRequest_Create_Rejects_WhenContractNotActiveOrOverdue()
    {
        var (context, contractService, _, email, notifications, _) = CreateService("DepositPaid");
        await contractService.CreateAsync(BookingId, OwnerId);
        context.ChangeTracker.Clear();
        var service = CreateExtensionRequestService(context, contractService, notifications, email);

        var act = async () => await service.CreateAsync(BookingId, 2, null, CustomerId);

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("đang hiệu lực"));
    }

    [Fact]
    public async Task ExtensionRequest_Create_Succeeds_BlocksDuplicatePending_AndNotifiesOwner()
    {
        var (context, contractService, _, email, notifications, _) = CreateService();
        var (_, request, _) = await CreatePendingRequestAsync(context, contractService, notifications, email);

        request.Status.Should().Be("Pending");
        request.AdditionalDays.Should().Be(2);
        request.CustomerId.Should().Be(CustomerId);

        var saved = await context.ExtensionRequests.AsNoTracking().SingleAsync();
        saved.BookingId.Should().Be(BookingId);
        saved.Note.Should().BeNull();

        notifications.Created.Should().ContainSingle(n =>
            n.UserId == OwnerId && n.DeduplicationKey == $"extension-request:{saved.Id}:create");
        email.Notifications.Should().Contain(e => e.Email == "owner@example.com" && e.Title == "Yêu cầu gia hạn hợp đồng");

        var service = CreateExtensionRequestService(context, contractService, notifications, email);
        var duplicate = async () => await service.CreateAsync(BookingId, 3, null, CustomerId);
        (await duplicate.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("Đã có yêu cầu gia hạn"));
    }

    [Fact]
    public async Task ExtensionRequest_Create_Rejects_InvalidDays()
    {
        var (context, contractService, _, email, notifications, _) = CreateService();
        var contract = await contractService.CreateAsync(BookingId, OwnerId);
        contract.Status = ContractStatus.Active;
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        await PreparePaidBookingForExtensionAsync(context);
        var service = CreateExtensionRequestService(context, contractService, notifications, email);

        var zero = async () => await service.CreateAsync(BookingId, 0, null, CustomerId);
        (await zero.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("lớn hơn 0"));

        var tooMany = async () => await service.CreateAsync(BookingId, 91, null, CustomerId);
        (await tooMany.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("tối đa là 90"));
    }

    [Fact]
    public async Task ExtensionRequest_Approve_ByNonOwner_Fails()
    {
        var (context, contractService, _, email, notifications, _) = CreateService();
        var (_, request, _) = await CreatePendingRequestAsync(context, contractService, notifications, email);
        var service = CreateExtensionRequestService(context, contractService, notifications, email);

        var act = async () => await service.ApproveAsync(request.Id, 999);

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("Chỉ chủ xe"));
    }

    [Fact]
    public async Task ExtensionRequest_Approve_CreatesExtension_MarksApproved_AndNotifiesCustomer()
    {
        var (context, contractService, _, email, notifications, _) = CreateService();
        var (contract, request, _) = await CreatePendingRequestAsync(context, contractService, notifications, email);
        var service = CreateExtensionRequestService(context, contractService, notifications, email);

        var result = await service.ApproveAsync(request.Id, OwnerId);

        result.Status.Should().Be("Approved");
        result.NewContractId.Should().NotBeNull();

        var saved = await context.ExtensionRequests.AsNoTracking().SingleAsync(x => x.Id == request.Id);
        saved.Status.Should().Be("Approved");
        saved.RespondedBy.Should().Be(OwnerId);
        saved.RespondedAt.Should().NotBeNull();

        var extension = await context.Contracts.AsNoTracking().SingleAsync(c => c.Id == result.NewContractId);
        extension.Status.Should().Be(ContractStatus.PendingSigning);
        extension.Version.Should().Be("1.1");
        (await context.Contracts.AsNoTracking().SingleAsync(c => c.Id == contract.Id)).Status.Should().Be(ContractStatus.Superseded);

        notifications.Created.Should().ContainSingle(n =>
            n.UserId == CustomerId && n.DeduplicationKey == $"extension-request:{request.Id}:approve");
        email.Notifications.Should().Contain(e => e.Email == "customer@example.com" && e.Title == "Yêu cầu gia hạn được duyệt");
    }

    [Fact]
    public async Task ExtensionRequest_Approve_WhenScheduleConflict_KeepsRequestPending()
    {
        var (context, contractService, _, email, notifications, _) = CreateService();
        var (_, request, _) = await CreatePendingRequestAsync(context, contractService, notifications, email);

        var fake = new FakeContractService
        {
            CreateExtensionResult = () => throw new ValidationException(
                ["Không thể gia hạn: lịch xe bị trùng hoặc không còn đủ 60 phút kiểm tra, vệ sinh trước chuyến kế tiếp."])
        };
        var service = CreateExtensionRequestService(context, fake, notifications, email);

        var act = async () => await service.ApproveAsync(request.Id, OwnerId);
        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("lịch xe bị trùng"));

        var saved = await context.ExtensionRequests.AsNoTracking().SingleAsync(x => x.Id == request.Id);
        saved.Status.Should().Be("Pending");
        saved.RespondedAt.Should().BeNull();
    }

    [Fact]
    public async Task ExtensionRequest_Approve_WhenAlreadyProcessed_Fails()
    {
        var (context, contractService, _, email, notifications, _) = CreateService();
        var (_, request, _) = await CreatePendingRequestAsync(context, contractService, notifications, email);
        var service = CreateExtensionRequestService(context, contractService, notifications, email);
        await service.ApproveAsync(request.Id, OwnerId);

        var again = async () => await service.ApproveAsync(request.Id, OwnerId);
        (await again.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("đã được xử lý"));
    }

    [Fact]
    public async Task ExtensionRequest_Reject_RequiresReason()
    {
        var (context, contractService, _, email, notifications, _) = CreateService();
        var (_, request, _) = await CreatePendingRequestAsync(context, contractService, notifications, email);
        var service = CreateExtensionRequestService(context, contractService, notifications, email);

        var act = async () => await service.RejectAsync(request.Id, OwnerId, "   ");

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("lý do"));
    }

    [Fact]
    public async Task ExtensionRequest_Reject_MarksRejected_AndNotifiesCustomer()
    {
        var (context, contractService, _, email, notifications, _) = CreateService();
        var (_, request, _) = await CreatePendingRequestAsync(context, contractService, notifications, email);
        var service = CreateExtensionRequestService(context, contractService, notifications, email);

        var result = await service.RejectAsync(request.Id, OwnerId, "Xe đã có lịch thuê");

        result.Status.Should().Be("Rejected");
        result.RejectReason.Should().Be("Xe đã có lịch thuê");

        var saved = await context.ExtensionRequests.AsNoTracking().SingleAsync(x => x.Id == request.Id);
        saved.Status.Should().Be("Rejected");
        saved.RespondedBy.Should().Be(OwnerId);
        saved.RespondedAt.Should().NotBeNull();

        notifications.Created.Should().ContainSingle(n =>
            n.UserId == CustomerId && n.DeduplicationKey == $"extension-request:{request.Id}:reject");
    }

    [Fact]
    public async Task ExtensionRequest_GetByBooking_Rejects_NonParty()
    {
        var (context, contractService, _, email, notifications, _) = CreateService();
        await CreatePendingRequestAsync(context, contractService, notifications, email);
        var service = CreateExtensionRequestService(context, contractService, notifications, email);

        var act = async () => await service.GetByBookingAsync(BookingId, 888);

        (await act.Should().ThrowAsync<ValidationException>()).Which
            .Errors.Should().Contain(e => e.Contains("Chỉ chủ xe hoặc khách thuê"));
    }
}

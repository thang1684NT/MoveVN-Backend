using FluentAssertions;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Admin.DTOs;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Chats.DTOs;
using MoveVN.Application.Modules.Chats.Interfaces;
using MoveVN.Application.Modules.Chats.Services;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.Owner.DTOs;
using MoveVN.Domain.Documents;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

public partial class ChatSendMessageTests
{
    private sealed class FakeChatRepository : IChatRepository
    {
        public bool FailAdd { get; set; }
        public bool DetachedReads { get; set; }
        public int WaitForReaders { get; set; }
        private int _readers;
        private readonly TaskCompletionSource _readsReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly object _activityLock = new();
        public Task<ChatMessageDocument?> GetMessageAsync(string roomId, string messageId, CancellationToken cancellationToken = default)
            => Task.FromResult(Messages.FirstOrDefault(message => message.RoomId == roomId && message.Id == messageId && !message.IsDeleted));
        public Task<List<ChatMessageDocument>> GetMessagesByIdsAsync(string roomId, IEnumerable<string> ids, CancellationToken cancellationToken = default)
            => Task.FromResult(Messages.Where(message => message.RoomId == roomId && ids.Contains(message.Id!) && !message.IsDeleted).ToList());
        public Task<ChatMessageDocument?> GetMessageByClientIdAsync(string roomId, string senderId, string clientId, CancellationToken cancellationToken = default)
            => Task.FromResult(Messages.FirstOrDefault(message => message.RoomId == roomId && message.SenderId == senderId && message.ClientMessageId == clientId && !message.IsDeleted));
        public Task<(List<ChatMessageDocument> Items, int Total)> QueryMessagesAsync(string roomId, string? keyword, bool imagesOnly, int page, int pageSize, CancellationToken cancellationToken = default)
        {
            var found = Messages.Where(message => message.RoomId == roomId && !message.IsDeleted && (!imagesOnly || message.Attachments.Count > 0));
            if (keyword is not null) found = found.Where(message => System.Text.RegularExpressions.Regex.IsMatch(message.Content ?? "", ChatMessageRules.SearchPattern(keyword), System.Text.RegularExpressions.RegexOptions.IgnoreCase));
            var list = found.OrderByDescending(message => message.SentAt).ToList();
            return Task.FromResult((list.Skip((page - 1) * pageSize).Take(pageSize).ToList(), list.Count));
        }
        public ChatRoomDocument? Room { get; set; } = DefaultRoom();
        public List<ChatMessageDocument> Messages { get; } = [];
        public ChatRoomDocument? ReplacedRoom { get; private set; }
        public List<ChatRoomDocument>? RoomList { get; set; }
        public DateTime? ReadThrough { get; private set; }
        public Action? BeforeMarkRead { get; set; }

        public async Task<ChatRoomDocument?> GetRoomByIdAsync(string roomId, CancellationToken cancellationToken = default)
        {
            var result = Room is not null && Room.Id == roomId ? Room : null;
            if (DetachedReads && result is not null)
                result = System.Text.Json.JsonSerializer.Deserialize<ChatRoomDocument>(System.Text.Json.JsonSerializer.Serialize(result));
            if (WaitForReaders > 0)
            {
                if (Interlocked.Increment(ref _readers) >= WaitForReaders) _readsReady.TrySetResult();
                await _readsReady.Task.WaitAsync(cancellationToken);
            }
            return result;
        }

        public Task<ChatRoomDocument> ApplyMessageActivityAsync(ChatMessageDocument message, IReadOnlyCollection<string> recipientIds, CancellationToken cancellationToken = default)
        {
            lock (_activityLock)
            {
                var room = Room!;
                foreach (var id in recipientIds.Distinct()) room.UnreadCount[id] = room.UnreadCount.GetValueOrDefault(id) + 1;
                if (room.LastMessage is null || room.LastMessage.SentAt <= message.SentAt)
                    room.LastMessage = new LastMessageDocument { Text = !string.IsNullOrEmpty(message.Content) ? message.Content : $"Đã gửi {message.Attachments.Count} ảnh", SenderId = message.SenderId, SentAt = message.SentAt };
                if (room.UpdatedAt < message.SentAt) room.UpdatedAt = message.SentAt;
                ReplacedRoom = room;
                return Task.FromResult(room);
            }
        }

        public Task AddMessageAsync(ChatMessageDocument message, CancellationToken cancellationToken = default)
        {
            if (FailAdd) throw new InvalidOperationException("Database unavailable");
            message.Id ??= $"msg-{Messages.Count + 1}";
            lock (_activityLock) Messages.Add(message);
            return Task.CompletedTask;
        }

        public Task ReplaceRoomAsync(ChatRoomDocument room, CancellationToken cancellationToken = default)
        {
            ReplacedRoom = room;
            return Task.CompletedTask;
        }

        public Task<ChatRoomDocument?> GetRoomByBookingIdAsync(long bookingId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<ChatRoomDocument>> GetRoomsByBookingIdAsync(long bookingId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<ChatRoomDocument>> GetRoomsByUserIdAsync(long userId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<ChatRoomDocument>> GetAllRoomsByUserIdAsync(long userId, CancellationToken cancellationToken = default)
            => Task.FromResult(RoomList ?? (Room is null ? [] : new List<ChatRoomDocument> { Room }));
        public Task<int> CountRoomsByUserIdAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<ChatRoomDocument> GetOrCreateRoomAsync(ChatRoomDocument room, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task AddRoomAsync(ChatRoomDocument room, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<ChatMessageDocument>> GetMessagesAsync(string roomId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<int> CountMessagesAsync(string roomId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task MarkMessagesReadAsync(string roomId, long readerUserId, DateTime readThrough, CancellationToken cancellationToken = default)
        {
            ReadThrough = readThrough;
            BeforeMarkRead?.Invoke();
            return Task.CompletedTask;
        }

        public Task<ChatRoomDocument?> MarkRoomReadAsync(string roomId, long readerUserId, DateTime readThrough, CancellationToken cancellationToken = default)
        {
            if (Room is not null && (Room.LastMessage is null || Room.LastMessage.SentAt <= readThrough))
                Room.UnreadCount[readerUserId.ToString()] = 0;
            return Task.FromResult(Room);
        }
    }

    private sealed class FakeRealtimeDispatcher : IChatRealtimeDispatcher
    {
        public bool Fail { get; set; }
        public List<(string RoomId, List<long> ParticipantIds, ChatMessageCreatedPayload Payload)> Calls { get; } = [];
        public Task SendMessageCreatedAsync(string roomId, IEnumerable<long> participantUserIds, ChatMessageCreatedPayload payload, CancellationToken cancellationToken = default)
        {
            if (Fail) throw new InvalidOperationException("Realtime unavailable");
            lock (Calls) Calls.Add((roomId, participantUserIds.ToList(), payload));
            return Task.CompletedTask;
        }
        public Task SendRoomUpdatedAsync(string roomId, IEnumerable<long> participantUserIds, ChatRoomResponse room, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class CapturingNotificationService : INotificationService
    {
        public bool Fail { get; set; }
        public List<CreateNotificationRequest> Created { get; } = [];
        public Task<NotificationResponse> CreateAsync(CreateNotificationRequest request, CancellationToken cancellationToken = default)
        {
            if (Fail) throw new InvalidOperationException("Notification unavailable");
            lock (Created)
                if (request.DeduplicationKey is null || !Created.Any(item => item.UserId == request.UserId && item.DeduplicationKey == request.DeduplicationKey))
                    Created.Add(request);
            return Task.FromResult(new NotificationResponse());
        }
        public Task<PagedResult<NotificationResponse>> GetMineAsync(bool? unreadOnly, int page, int pageSize, CancellationToken cancellationToken = default, string? lang = null, string? category = null) => throw new NotImplementedException();
        public Task<NotificationUnreadCountResponse> GetUnreadCountAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<NotificationResponse> MarkAsReadAsync(long id, CancellationToken cancellationToken = default, string? lang = null) => throw new NotImplementedException();
        public Task<MarkAllNotificationsReadResponse> MarkAllAsReadAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<BroadcastNotificationResponse> BroadcastAsync(BroadcastNotificationRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class FakeUserRepository : IUserRepository
    {
        private readonly Dictionary<long, User> _users = new()
        {
            [1] = new User { Id = 1, FullName = "Customer One", Email = "customer@test.com" },
            [2] = new User { Id = 2, FullName = "Owner Two", Email = "owner@test.com" },
            [3] = new User { Id = 3, FullName = "Staff Three", Email = "staff@test.com" }
        };

        public Task<User?> GetByIdAsync(long id, CancellationToken cancellationToken = default) => Task.FromResult(_users.GetValueOrDefault(id));
        public Task<User?> GetByIdTrackedAsync(long id, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<User?> GetByEmailAsync(string email, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> ExistsByEmailAsync(string email, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> ExistsByPhoneAsync(string phone, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task AddAsync(User user, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task AddCustomerProfileAsync(CustomerProfile profile, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task AddOwnerProfileAsync(OwnerProfile profile, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task AddStaffProfileAsync(StaffProfile profile, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<StaffProfile?> GetStaffProfileByUserIdAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public void Update(User user) => throw new NotImplementedException();
        public Task<CustomerProfile?> GetCustomerProfileByUserIdAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<CustomerProfile?> GetByNationalIdHashAsync(string hash, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public void UpdateCustomerProfile(CustomerProfile profile) => throw new NotImplementedException();
        public Task<OwnerProfile?> GetOwnerProfileByUserIdAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public void UpdateOwnerProfile(OwnerProfile profile) => throw new NotImplementedException();
        public Task AddOwnerApplicationAsync(OwnerApplication application, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OwnerApplication?> GetLatestOwnerApplicationByUserIdAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> HasActiveOwnerApplicationAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public void UpdateOwnerApplication(OwnerApplication application) => throw new NotImplementedException();
        public Task AddVerificationRequestAsync(VerificationRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public void UpdateVerificationRequest(VerificationRequest request) => throw new NotImplementedException();
        public Task<VerificationRequest?> GetVerificationRequestByIdAsync(long id, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<VerificationRequest?> GetLatestNationalIdVerificationByUserIdAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<VerificationRequest>> GetVerificationRequestsByUserIdAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<(List<NationalIdVerificationListItem> Items, int TotalCount)> GetNationalIdVerificationsPagedAsync(string? status, string? keyword, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<NationalIdVerificationDetailDto?> GetNationalIdVerificationDetailAsync(long id, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<(List<AdminUserListItem> Items, int TotalCount)> GetAdminUserListAsync(string? keyword, string? sortBy, string? role, string? status, bool? isOnline, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OwnerApplication?> GetOwnerApplicationByIdAsync(long id, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<StaffOwnerApplicationQueryResult>> GetOwnerApplicationsByFilterAsync(string? status, string? keyword, DateTime? fromDate, DateTime? toDate, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<OwnerApplicationCurrentData?> GetOwnerApplicationCurrentDataAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<User>> GetUsersByRoleAsync(IEnumerable<string> roles, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<User>> GetAllActiveUsersAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<User>> GetUsersByIdsAsync(IEnumerable<long> ids, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class FakeBookingRepository : IBookingRepository
    {
        public Task<MoveVN.Application.Modules.Bookings.Services.BookingRestriction> GetRestrictionAsync(Booking booking, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<Booking?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
            => Task.FromResult<Booking?>(id == 77 ? new Booking { Id = 77, BookingCode = "BK77", CustomerId = 1, OwnerId = 2, VehicleId = 200 } : null);
        public Task<List<Booking>> FindAsync(System.Linq.Expressions.Expression<Func<Booking, bool>> predicate, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Vehicle?> GetVehicleByIdAsync(long vehicleId, CancellationToken cancellationToken = default)
            => Task.FromResult<Vehicle?>(vehicleId == 200 ? new Vehicle { Id = 200, VehicleType = "Car", LicensePlate = "51A-12345" } : null);
        public Task AddAsync(Booking booking, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task AddSurchargeTermsAsync(IEnumerable<BookingSurchargeTerm> terms, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<VehicleSurchargePolicy>> GetActiveSurchargePoliciesAsync(long vehicleId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<BookingSurchargeTerm>> GetSurchargeTermsAsync(long bookingId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task AddSurchargeAsync(BookingSurcharge surcharge, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<BookingSurcharge>> GetSurchargesAsync(long bookingId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<BookingPricingDetail>> GetPricingDetailsAsync(long bookingId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task AddPricingDetailsAsync(IEnumerable<BookingPricingDetail> details, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<int> RemovePricingDetailsAfterAsync(long bookingId, DateOnly afterDate, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public void Update(Booking booking) => throw new NotImplementedException();
        public Task<bool> HasOverlapAsync(long vehicleId, DateTime startDate, DateTime endDate, long? excludeBookingId = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<Booking>> GetOverlappingBookingsAsync(long vehicleId, DateTime startDate, DateTime endDate, long? excludeBookingId = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<CustomerProfile?> GetCustomerProfileByUserIdAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<TrustScore?> GetTrustScoreByUserIdAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task BumpTrustPenaltyAsync(long userId, int penaltyCount, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task ReturnPromotionUsageAsync(long bookingId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<BookingCustomerReviewStats> GetOwnerReviewStatsForCustomerAsync(long customerId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<int> CountActiveBookingsByCustomerAsync(long customerId, long? excludeBookingId = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<int> CountRecentBookingsByCustomerAsync(long customerId, DateTime since, long? excludeBookingId = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<VehicleModelVariant?> GetVariantByIdAsync(int variantId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> IsLicenseClassCompatibleAsync(string licenseClassCode, int requiredLicenseClassId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<string?> GetLicenseClassCodeByIdAsync(int licenseClassId, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
        public Task AddStatusHistoryAsync(BookingStatusHistory history, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<BookingStatusHistoryDto>> GetStatusHistoryAsync(long bookingId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task AddInspectionReportAsync(InspectionReport report, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task AddCheckInOutImageAsync(CheckInOutImage image, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> HasInspectionReportAsync(long bookingId, string type, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<InspectionReport?> GetInspectionReportAsync(long bookingId, string type, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<InspectionReport>> GetInspectionReportsAsync(long bookingId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<CheckInOutImage>> GetCheckInOutImagesAsync(long bookingId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<(List<BookingResponse> Items, int TotalCount)> GetByCustomerPagedAsync(long customerId, BookingListRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<(List<BookingResponse> Items, int TotalCount)> GetByOwnerPagedAsync(long ownerId, BookingListRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<(List<BookingResponse> Items, int TotalCount)> GetAllPagedAsync(BookingListRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<Booking>> GetExpiredPendingAsync(DateTime threshold, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<Booking>> GetExpiredApprovedAsync(DateTime now, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<Booking>> GetOverdueDepositPaidAsync(DateTime threshold, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<Booking>> GetCompletedWithHeldEscrowAsync(int batchSize, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<Booking>> GetReturnedAwaitingReceiptAsync(DateTime threshold, int batchSize, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task AddReviewAsync(Review review, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Review?> GetReviewByIdAsync(long reviewId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task AddReviewReplyAsync(ReviewReply reply, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task SaveReviewReplyAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<Review>> GetReviewsByBookingIdAsync(long bookingId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<Review>> GetReviewsByVehicleIdAsync(long vehicleId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<(int Total, decimal? AverageRating)> GetPublicReviewStatsByRevieweeIdAsync(long revieweeId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<(int Total, decimal? AverageRating)> GetPublicReviewStatsByRevieweeIdAndRoleAsync(long revieweeId, bool revieweeIsOwner, CancellationToken cancellationToken = default) => Task.FromResult<(int Total, decimal? AverageRating)>((0, null));
        public Task<List<Review>> GetRecentPublicReviewsByRevieweeIdAsync(long revieweeId, int take, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Dictionary<int, int>> GetPublicReviewRatingCountsByRevieweeIdAndRoleAsync(long revieweeId, bool revieweeIsOwner, CancellationToken cancellationToken = default) => Task.FromResult(new Dictionary<int, int>());
        public Task<(int Total, List<Review> Reviews)> GetPublicReviewsByRevieweeIdAndRoleAsync(long revieweeId, bool revieweeIsOwner, int skip, int take, byte? rating, string sort, CancellationToken cancellationToken = default) => Task.FromResult<(int Total, List<Review> Reviews)>((0, []));
        public Task<bool> HasReviewAsync(long bookingId, long reviewerId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<int> CountCompletedTripsAsOwnerAsync(long ownerId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<int> CountCompletedTripsAsCustomerAsync(long customerId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<DateOnly?> GetNextAvailableDateAsync(long vehicleId, DateTime startDate, DateTime endDate, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task SaveChangesAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class Fixture
    {
        public FakeChatRepository ChatRepository { get; } = new();
        public FakeRealtimeDispatcher Realtime { get; } = new();
        public CapturingNotificationService Notifications { get; } = new();
        public FakeImageStorage Images { get; } = new();
        public ChatService Service { get; }
        public Fixture() => Service = new ChatService(new FakeBookingRepository(), new FakeUserRepository(), ChatRepository, Realtime, Notifications, Images);
    }

    private static ChatRoomDocument DefaultRoom() => new()
    {
        Id = "room-1",
        BookingId = "77",
        RoomType = "booking",
        Participants =
        [
            new ChatParticipantDocument { UserId = "1", Role = "Customer" },
            new ChatParticipantDocument { UserId = "2", Role = "Owner" },
            new ChatParticipantDocument { UserId = "3", Role = "Staff" }
        ],
        UnreadCount = new Dictionary<string, int> { ["1"] = 0, ["2"] = 2, ["3"] = 0 },
        IsActive = true,
        CreatedAt = DateTime.UtcNow.AddDays(-1),
        UpdatedAt = DateTime.UtcNow.AddDays(-1)
    };

    private static SendChatMessageRequest Request(string content = "Hello owner") => new() { Content = content };

    [Fact]
    public async Task ReadingRoom_PreservesActivityAndDoesNotReplaceRoom()
    {
        var fx = new Fixture();
        var room = fx.ChatRepository.Room!;
        var originalUpdatedAt = room.UpdatedAt;
        room.LastMessage = new LastMessageDocument { Text = "Existing message", SenderId = "1", SentAt = originalUpdatedAt };

        var response = await fx.Service.MarkRoomAsReadAsync("room-1", 2);

        response.UnreadCount.Should().Be(0);
        response.UpdatedAt.Should().Be(originalUpdatedAt);
        response.LastMessage!.Text.Should().Be("Existing message");
        fx.ChatRepository.ReplacedRoom.Should().BeNull();
        fx.ChatRepository.ReadThrough.Should().Be(originalUpdatedAt);
        room.UnreadCount["3"].Should().Be(0);
    }

    [Fact]
    public async Task ReadingRoom_WhenNewMessageArrives_PreservesNewMessageAndUnreadCount()
    {
        var fx = new Fixture();
        var room = fx.ChatRepository.Room!;
        var initialTime = room.UpdatedAt;
        room.LastMessage = new LastMessageDocument { Text = "Old", SenderId = "1", SentAt = initialTime };
        fx.ChatRepository.BeforeMarkRead = () =>
        {
            room.LastMessage = new LastMessageDocument { Text = "New", SenderId = "1", SentAt = initialTime.AddSeconds(1) };
            room.UnreadCount["2"] = 3;
        };

        var response = await fx.Service.MarkRoomAsReadAsync("room-1", 2);

        response.LastMessage!.Text.Should().Be("New");
        response.UnreadCount.Should().Be(3);
        fx.ChatRepository.ReadThrough.Should().Be(initialTime);
        fx.ChatRepository.ReplacedRoom.Should().BeNull();
    }

    [Fact]
    public async Task ListingRooms_IgnoresReadTimeForEmptyRooms_AndUsesStableTieBreak()
    {
        var fx = new Fixture();
        var empty = DefaultRoom();
        empty.Id = "room-z";
        empty.BookingId = "78";
        empty.CreatedAt = DateTime.UtcNow.AddDays(-3);
        empty.UpdatedAt = DateTime.UtcNow.AddDays(1);
        var first = DefaultRoom();
        first.Id = "room-a";
        first.LastMessage = new LastMessageDocument { Text = "Newer activity", SenderId = "1", SentAt = empty.CreatedAt.AddDays(1) };
        var second = DefaultRoom();
        second.Id = "room-b";
        second.BookingId = "79";
        second.LastMessage = first.LastMessage;
        fx.ChatRepository.RoomList = [empty, second, first];

        var response = await fx.Service.GetRoomsAsync(1, new ChatRoomListRequest());

        response.Items.Select(room => room.Id).Should().Equal("room-a", "room-b", "room-z");
    }

    [Fact]
    public async Task ReadingRoom_AsNonParticipant_ThrowsForbiddenBeforeUpdating()
    {
        var fx = new Fixture();
        var ex = await Assert.ThrowsAsync<AppException>(() => fx.Service.MarkRoomAsReadAsync("room-1", 99));
        ex.ErrorCode.Should().Be(ErrorCode.FORBIDDEN);
        fx.ChatRepository.ReadThrough.Should().BeNull();
    }

    [Fact]
    public async Task UTCID01_SendMessage_WithValidContent_CreatesMessageUpdatesRoomPushesRealtimeAndNotifiesRecipients()
    {
        var fx = new Fixture();
        var result = await fx.Service.SendMessageAsync("room-1", 1, Request("Hello owner"));
        result.Content.Should().Be("Hello owner");
        fx.ChatRepository.Messages.Should().ContainSingle();
        fx.ChatRepository.ReplacedRoom!.UnreadCount["2"].Should().Be(3);
        fx.ChatRepository.ReplacedRoom.UnreadCount["3"].Should().Be(1);
        fx.Realtime.Calls.Should().ContainSingle().Which.ParticipantIds.Should().BeEquivalentTo([1, 2, 3]);
        fx.Realtime.Calls.Single().Payload.RecipientUnreadCounts.Should().BeEquivalentTo(
            new Dictionary<string, int> { ["1"] = 0, ["2"] = 3, ["3"] = 1 });
        fx.Notifications.Created.Select(x => x.UserId).Should().BeEquivalentTo([2, 3]);
        fx.Notifications.Created.Should().OnlyContain(x => x.Title == "Tin nhắn mới từ Customer One" && x.Body == "Hello owner");
    }

    [Fact]
    public async Task UTCID02_SendMessage_WithLeadingTrailingSpaces_TrimsContent()
    {
        var fx = new Fixture();
        var result = await fx.Service.SendMessageAsync("room-1", 1, Request("  Hello trimmed  "));
        result.Content.Should().Be("Hello trimmed");
    }

    [Fact]
    public async Task UTCID03_SendMessage_WithExactlyTwoThousandCharacters_Succeeds()
    {
        var fx = new Fixture();
        var result = await fx.Service.SendMessageAsync("room-1", 1, Request(new string('A', 2000)));
        result.Content.Should().HaveLength(2000);
    }

    [Fact]
    public async Task UTCID04_SendMessage_WhenRoomNotFound_ThrowsNotFound()
    {
        var fx = new Fixture();
        var ex = await Assert.ThrowsAsync<AppException>(() => fx.Service.SendMessageAsync("missing-room", 1, Request()));
        ex.ErrorCode.Should().Be(ErrorCode.NOT_FOUND);
    }

    [Fact]
    public async Task UTCID05_SendMessage_WhenSenderIsNotParticipant_ThrowsForbidden()
    {
        var fx = new Fixture();
        var ex = await Assert.ThrowsAsync<AppException>(() => fx.Service.SendMessageAsync("room-1", 999, Request()));
        ex.ErrorCode.Should().Be(ErrorCode.FORBIDDEN);
    }

    [Fact]
    public async Task UTCID06_SendMessage_WithEmptyContent_ThrowsValidation()
    {
        var fx = new Fixture();
        var ex = await Assert.ThrowsAsync<AppException>(() => fx.Service.SendMessageAsync("room-1", 1, Request("")));
        ex.ErrorCode.Should().Be(ErrorCode.VALIDATION_ERROR);
    }

    [Fact]
    public async Task UTCID07_SendMessage_WithWhitespaceContent_ThrowsValidation()
    {
        var fx = new Fixture();
        var ex = await Assert.ThrowsAsync<AppException>(() => fx.Service.SendMessageAsync("room-1", 1, Request("   ")));
        ex.ErrorCode.Should().Be(ErrorCode.VALIDATION_ERROR);
    }

    [Fact]
    public async Task UTCID08_SendMessage_WithContentAboveMaxLength_ThrowsValidation()
    {
        var fx = new Fixture();
        var ex = await Assert.ThrowsAsync<AppException>(() => fx.Service.SendMessageAsync("room-1", 1, Request(new string('A', 2001))));
        ex.ErrorCode.Should().Be(ErrorCode.VALIDATION_ERROR);
    }

    [Fact]
    public async Task UTCID09_SendMessage_WithLongNotificationBody_TruncatesNotificationBody()
    {
        var fx = new Fixture();
        await fx.Service.SendMessageAsync("room-1", 1, Request(new string('B', 121)));
        fx.Notifications.Created.Should().OnlyContain(notification => notification.Body.Length == 120 && notification.Body.EndsWith("..."));
    }

    [Fact]
    public async Task UTCID10_SendMessage_FromOwner_PreservesOwnerSenderRole()
    {
        var fx = new Fixture();
        var result = await fx.Service.SendMessageAsync("room-1", 2, Request("Owner message"));

        result.SenderRole.Should().Be("Owner");
        fx.ChatRepository.Messages.Single().SenderRole.Should().Be("Owner");
        fx.Notifications.Created.Select(x => x.UserId).Should().BeEquivalentTo([1, 3]);
    }

    [Fact]
    public async Task UTCID11_SendMessage_FromStaff_PreservesStaffSenderRole()
    {
        var fx = new Fixture();
        var result = await fx.Service.SendMessageAsync("room-1", 3, Request("Staff message"));

        result.SenderRole.Should().Be("Staff");
        fx.ChatRepository.Messages.Single().SenderRole.Should().Be("Staff");
        fx.Notifications.Created.Select(x => x.UserId).Should().BeEquivalentTo([1, 2]);
    }
}

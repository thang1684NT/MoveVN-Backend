using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using MoveVN.Api.Hubs;
using MoveVN.Api.Services;
using MoveVN.Application.Modules.Chats.DTOs;

namespace MoveVN.Tests;

public class ChatRealtimeDispatcherTests
{
    private sealed class ClientProxy(string group, List<(string Group, string Event)> calls) : IClientProxy
    {
        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
        {
            calls.Add((group, method));
            return Task.CompletedTask;
        }
    }

    private sealed class HubClients : IHubClients
    {
        public List<(string Group, string Event)> Calls { get; } = [];
        public IClientProxy Group(string groupName) => new ClientProxy(groupName, Calls);
        public IClientProxy All => throw new NotImplementedException();
        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => throw new NotImplementedException();
        public IClientProxy Client(string connectionId) => throw new NotImplementedException();
        public IClientProxy Clients(IReadOnlyList<string> connectionIds) => throw new NotImplementedException();
        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => throw new NotImplementedException();
        public IClientProxy Groups(IReadOnlyList<string> groupNames) => throw new NotImplementedException();
        public IClientProxy User(string userId) => throw new NotImplementedException();
        public IClientProxy Users(IReadOnlyList<string> userIds) => throw new NotImplementedException();
    }

    private sealed class HubContext(HubClients clients) : IHubContext<ChatHub>
    {
        public IHubClients Clients => clients;
        public IGroupManager Groups => throw new NotImplementedException();
    }

    [Fact]
    public async Task SendingMessage_DeliversOncePerParticipant_WithoutDuplicateRoomBroadcast()
    {
        var clients = new HubClients();
        var dispatcher = new SignalRChatRealtimeDispatcher(new HubContext(clients));

        await dispatcher.SendMessageCreatedAsync("room-1", [1, 2, 2], new ChatMessageCreatedPayload());

        clients.Calls.Should().Equal(
            ("chat:user:1", "chat.messageCreated"),
            ("chat:user:2", "chat.messageCreated"));
    }
}

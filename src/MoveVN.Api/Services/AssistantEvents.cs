using Microsoft.AspNetCore.SignalR;
using MoveVN.Api.Hubs;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Api.Services;

public sealed class AssistantEvents(IHubContext<ChatHub> hub, ILogger<AssistantEvents> logger) : IAssistantEvents
{
    public async Task PublishAsync(long userId, Guid conversationId, string status, CancellationToken ct)
    {
        try { await hub.Clients.Group(ChatHubGroups.User(userId)).SendAsync("AssistantUpdated", new { conversationId, status }, ct); }
        catch (Exception ex) { logger.LogDebug("Assistant event delivery unavailable ({Type})", ex.GetType().Name); }
    }
}

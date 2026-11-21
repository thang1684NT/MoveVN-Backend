using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace MoveVN.Api.Hubs;

[Authorize(Roles = "Admin,Staff")]
public sealed class OperationsHub : Hub;

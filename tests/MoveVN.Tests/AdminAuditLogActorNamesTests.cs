using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MoveVN.Api.Controllers;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.AuditLogs.Interfaces;
using MoveVN.Domain.Documents;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class AdminAuditLogActorNamesTests
{
    public class AuditProxy : DispatchProxy
    {
        public List<AuditLogDocument> Logs { get; set; } = [];
        protected override object? Invoke(MethodInfo? method, object?[]? args)
            => method!.Name == nameof(IAuditLogService.GetPagedAsync)
                ? Task.FromResult((Logs, Logs.Count)) : throw new NotSupportedException();
    }
    public class UsersProxy : DispatchProxy
    {
        public List<long[]> Requests { get; } = [];
        public List<User> Users { get; set; } = [];
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name != nameof(IUserRepository.GetUsersByIdsAsync)) throw new NotSupportedException();
            var ids = ((IEnumerable<long>)args![0]!).ToArray(); Requests.Add(ids);
            return Task.FromResult(Users.Where(user => ids.Contains(user.Id)).ToList());
        }
    }

    private static async Task<(JsonElement Items, UsersProxy Users)> Read(List<AuditLogDocument> logs, params User[] users)
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var audits = DispatchProxy.Create<IAuditLogService, AuditProxy>(); ((AuditProxy)audits).Logs = logs;
        var repository = DispatchProxy.Create<IUserRepository, UsersProxy>(); ((UsersProxy)repository).Users = users.ToList();
        var controller = new AdminAuditLogController(audits, new AuditLogTargetResolver(db), repository);
        var result = await controller.GetPaged();
        var response = ((OkObjectResult)result.Result!).Value as ApiResponse<object>;
        var data = JsonSerializer.SerializeToElement(response!.Data, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        return (data.GetProperty("items"), (UsersProxy)repository);
    }

    [Fact]
    public async Task Page_ResolvesNamesByActorIdInOneBatch_PreservesStoredNamesAndIdentifiers()
    {
        var (items, repository) = await Read([
            new() { Id = "one", ActorId = 8, ActorRole = "Owner", EntityType = "Booking", EntityId = 40, Action = "Booking.Approve" },
            new() { Id = "two", ActorId = 8, ActorRole = "Owner", EntityType = "User", EntityId = 40, Action = "UpdateInfo" },
            new() { Id = "snapshot", ActorId = 40, ActorName = "  Tên tại thời điểm ghi log  ", ActorRole = "Customer", EntityType = "Booking", EntityId = 8 },
            new() { Id = "missing", ActorId = 99, ActorRole = "Owner" },
            new() { Id = "blank", ActorId = 3, ActorRole = "Staff" },
            new() { Id = "system", ActorRole = "System" },
            new() { Id = "invalid", ActorId = 0, ActorRole = "System" },
        ], new User { Id = 8, FullName = "  Huỳnh Tiến Duy  " }, new User { Id = 40, FullName = "Tên đã đổi" }, new User { Id = 3, FullName = " " });

        repository.Requests.Should().ContainSingle(); repository.Requests.Single().Should().BeEquivalentTo([8L, 99L, 3L]);
        var rows = items.EnumerateArray().ToArray();
        rows[0].GetProperty("actorName").GetString().Should().Be("Huỳnh Tiến Duy");
        rows[1].GetProperty("actorName").GetString().Should().Be("Huỳnh Tiến Duy");
        rows[0].GetProperty("actorId").GetInt64().Should().Be(8);
        rows[0].GetProperty("entityId").GetInt64().Should().Be(40);
        rows[0].GetProperty("actorRole").GetString().Should().Be("Owner");
        rows[2].GetProperty("actorName").GetString().Should().Be("Tên tại thời điểm ghi log");
        foreach (var index in new[] { 3, 4, 5, 6 }) rows[index].GetProperty("actorName").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Page_WithStoredNamesOrSystemActions_DoesNotQueryUserRecords()
    {
        var (items, repository) = await Read([
            new() { ActorId = 8, ActorName = "Huỳnh Tiến Duy", ActorRole = "Owner" },
            new() { ActorRole = "System" },
        ]);
        repository.Requests.Should().BeEmpty(); items.GetArrayLength().Should().Be(2);
    }
}

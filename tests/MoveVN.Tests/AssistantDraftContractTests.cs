using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MoveVN.Api.Controllers;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Extensions;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public sealed class AssistantDraftContractTests
{
    [Fact]
    public void Draft_controller_uses_application_interfaces_only()
    {
        var parameters = Assert.Single(typeof(AssistantDraftController).GetConstructors()).GetParameters();
        Assert.All(parameters, parameter =>
        {
            Assert.True(parameter.ParameterType.IsInterface);
            Assert.Same(typeof(IAssistantService).Assembly, parameter.ParameterType.Assembly);
        });
        Assert.DoesNotContain(typeof(IAssistantService).Assembly.GetReferencedAssemblies(),
            reference => reference.Name is "MoveVN.Api" or "MoveVN.Infrastructure");
        Assert.DoesNotContain(typeof(AssistantConversation).Assembly.GetReferencedAssemblies(),
            reference => reference.Name is "MoveVN.Api" or "MoveVN.Infrastructure" or "MoveVN.Application");
    }

    [Fact]
    public void Controller_and_internal_services_share_draft_and_state_within_one_scope()
    {
        var services = new ServiceCollection();
        services.AddInfrastructure(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = "Host=unused.invalid"
        }).Build());
        // Resolve only the controller and its aliases. Never construct persistence or payment clients.
        services.AddScoped(_ => new ConversationContextStore(null!, null!));
        services.AddScoped(_ => new BookingDraftService(null!, null!, null!, null!, null!, null!, null!, null!));
        services.AddSingleton<ICurrentUserContext>(new Customer());
        using var provider = services.BuildServiceProvider(validateScopes: true);
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();
        var current = first.ServiceProvider;
        _ = ActivatorUtilities.CreateInstance<AssistantDraftController>(current);
        var drafts = current.GetRequiredService<IAssistantDraftService>();
        var state = current.GetRequiredService<IAssistantConversationStateReader>();
        Assert.Same(current.GetRequiredService<BookingDraftService>(), drafts);
        Assert.Same(current.GetRequiredService<ConversationContextStore>(), state);
        Assert.NotSame(second.ServiceProvider.GetRequiredService<IAssistantDraftService>(), drafts);
        Assert.NotSame(second.ServiceProvider.GetRequiredService<IAssistantConversationStateReader>(), state);
    }

    [Fact]
    public async Task Empty_draft_and_prepare_preserve_the_customer_and_operation_contract()
    {
        var id = Guid.NewGuid();
        var operationId = Guid.NewGuid();
        var drafts = new DraftStub();
        var controller = new AssistantDraftController(drafts, new ConversationContextStore(null!, null!), new Customer())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        var empty = Assert.IsType<OkObjectResult>((await controller.Get(id, default)).Result);
        var envelope = Assert.IsType<ApiResponse<DraftResponse?>>(empty.Value);
        Assert.True(envelope.Status);
        Assert.Null(envelope.Data);
        controller.Request.Headers["Idempotency-Key"] = operationId.ToString();
        var response = Assert.IsType<OkObjectResult>((await controller.Prepare(id, new(3), default)).Result);
        Assert.Equal((id, 42L, (int?)3, (Guid?)operationId), drafts.Prepared);
        Assert.Equal(4, Assert.IsType<ApiResponse<DraftResponse>>(response.Value).Data!.Version);
    }

    private sealed class DraftStub : IAssistantDraftService
    {
        public (Guid, long, int?, Guid?) Prepared { get; private set; }
        public Task<DraftResponse?> GetAsync(Guid conversationId, long userId, CancellationToken ct) =>
            Task.FromResult<DraftResponse?>(null);
        public Task<DraftResponse> PrepareAsync(Guid conversationId, long userId, int? version, CancellationToken ct,
            Guid? operationId = null)
        {
            Prepared = (conversationId, userId, version, operationId);
            return Task.FromResult(new DraftResponse(Guid.NewGuid(), 4, "Prepared", new(), [], null, null, null, null, DateTime.UtcNow));
        }
        public Task<DraftResponse> PatchAsync(Guid conversationId, long userId, int? version, JsonElement patch,
            CancellationToken ct, Guid? operationId = null) => throw new NotSupportedException();
        public Task<ConfirmActionResponse> ConfirmAsync(string token, long userId, ConfirmActionRequest request,
            CancellationToken ct, Guid? operationId = null) => throw new NotSupportedException();
        public Task<object> PaymentLinkAsync(Guid conversationId, long userId, CancellationToken ct,
            Guid? operationId = null) => throw new NotSupportedException();
        public Task<object> PaymentStatusAsync(long bookingId, long userId, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class Customer : ICurrentUserContext
    {
        public long? UserId => 42;
    }
}

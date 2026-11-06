using System.Reflection;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;
using MoveVN.Application.Modules.Payments.DTOs;
using MoveVN.Application.Modules.Payments.Interfaces;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Mongo;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class AssistantV3PaymentStatusTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Confirmed_payment_updates_draft_once_and_advances_only_current_attempt(bool stale)
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        var conversationId = Guid.NewGuid(); var messageId = Guid.NewGuid(); var attemptId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        db.Bookings.Add(new Booking { Id = 71, CustomerId = 1 });
        db.Payments.Add(new Payment { BookingId = 71, PayerId = 1, OrderCode = 123, Status = "Completed" });
        db.AssistantOperationReceipts.Add(new AssistantOperationReceipt { OperationId = messageId, ActorId = 1,
            ConversationId = conversationId, Kind = "turn", TurnSequence = 1, Status = "Processing",
            AttemptId = stale ? Guid.NewGuid() : attemptId, LeaseUntil = now.AddMinutes(1), DeadlineAt = now.AddMinutes(1) });
        await db.SaveChangesAsync();
        var documents = new MemoryAssistantDocuments();
        await documents.ApplyAsync(0, [MongoAssistantDocuments.Change(new AssistantConversation { Id = conversationId, UserId = 1 }),
            MongoAssistantDocuments.Change(new AssistantBookingDraft { Id = Guid.NewGuid(), ConversationId = conversationId,
                UserId = 1, BookingId = 71, Version = 4, Status = "PaymentPending" })], default);
        var session = new AssistantDocumentSession(db, documents, NullLogger<AssistantDocumentSession>.Instance);
        var service = new BookingDraftService(db, session, Proxy<IDynamicPricingService>(), Proxy<IPromotionService>(),
            Proxy<IBookingRepository>(), Proxy<IBookingService>(),
            Proxy<IPaymentService>((m,a) => Task.FromResult(new PaymentStatusResponse(123,"DepositPaid",200,200,true,"Confirmed"))),
            new ConfigurationBuilder().Build());
        using var execution = new AssistantTurnExecution(messageId, conversationId, 1, attemptId, 1, now, now.AddMinutes(1), 0, 4, 0);
        if (stale)
        {
            var failure = await FluentActions.Awaiting(() => service.PaymentStatusAsync(71,1,default)).Should().ThrowAsync<AssistantProviderException>();
            failure.Which.Code.Should().Be("AI_STALE_ATTEMPT");
            (await documents.ReadAsync<AssistantBookingDraft>(d => d.ConversationId == conversationId,default)).Single().Version.Should().Be(4);
            execution.DraftVersion.Should().Be(4);
            return;
        }
        await service.PaymentStatusAsync(71,1,default);
        execution.DraftVersion.Should().Be(5);
        await service.PaymentStatusAsync(71,1,default);
        var paid = (await documents.ReadAsync<AssistantBookingDraft>(d => d.ConversationId == conversationId,default)).Single();
        paid.Status.Should().Be("Paid"); paid.Version.Should().Be(5);
        await using var check = await session.BeginAsync(default);
        await session.AssertTurnAsync(conversationId,1,default); // A valid following tool/state commit must remain possible.
    }
    private static T Proxy<T>(Func<MethodInfo,object?[]?,object?>? handler = null) where T : class
    {
        var proxy = DispatchProxy.Create<T,AssistantToolProxy>();
        ((AssistantToolProxy)(object)proxy).Handler = handler ?? ((m,a) => throw new InvalidOperationException("Unexpected call: " + m.Name));
        return proxy;
    }
}

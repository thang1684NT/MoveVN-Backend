using System.Data.Common;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using MoveVN.Domain.Entities;

namespace MoveVN.Infrastructure.Persistence;

[Flags]
public enum OperationsArea { None = 0, Workspace = 1, Posts = 2 }

public sealed class OperationsChanges : DbTransactionInterceptor
{
    private sealed class Pending { public OperationsArea Areas; }
    private readonly ConditionalWeakTable<DbTransaction, Pending> _transactions = new();
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(1);
    private int _ready;

    internal static OperationsArea Capture(ChangeTracker tracker)
    {
        var areas = OperationsArea.None;
        foreach (var entry in tracker.Entries().Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
            areas |= entry.Entity switch
            {
                Vehicle => OperationsArea.Posts | OperationsArea.Workspace,
                SupportTicket or TicketMessage or SupportSlaCycle or Dispute or Booking or BookingStatusHistory
                    or VehicleDocument or VerificationRequest or ViolationReport or WithdrawalRequest => OperationsArea.Workspace,
                _ => OperationsArea.None
            };
        return areas;
    }

    internal void Record(DbTransaction? transaction, OperationsArea areas)
    {
        if (areas == OperationsArea.None) return;
        if (transaction is null) Publish(areas);
        else _transactions.GetValue(transaction, static _ => new Pending()).Areas |= areas;
    }

    private void Publish(OperationsArea areas)
    {
        Interlocked.Or(ref _ready, (int)areas);
        _wake.Writer.TryWrite(true);
    }

    public override void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData)
    {
        if (_transactions.TryGetValue(transaction, out var pending))
        {
            _transactions.Remove(transaction);
            Publish(pending.Areas);
        }
    }

    public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        TransactionCommitted(transaction, eventData);
        return Task.CompletedTask;
    }

    public ValueTask<bool> WaitAsync(CancellationToken ct) => _wake.Reader.ReadAsync(ct);
    public OperationsArea Take() => (OperationsArea)Interlocked.Exchange(ref _ready, 0);
}

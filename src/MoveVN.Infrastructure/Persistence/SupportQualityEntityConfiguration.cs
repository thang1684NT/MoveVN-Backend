using Microsoft.EntityFrameworkCore;
using MoveVN.Domain.Entities;

namespace MoveVN.Infrastructure.Persistence;

internal static class SupportQualityEntityConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        var policies = builder.Entity<SupportSlaPolicy>();
        policies.ToTable("SupportSlaPolicies", t => t.HasCheckConstraint("ck_support_policy_minutes",
            "response_minutes BETWEEN 1 AND 43200 AND resolution_minutes BETWEEN response_minutes AND 43200 AND warning_minutes BETWEEN 1 AND response_minutes"));
        policies.HasKey(x => x.Priority);
        policies.Property(x => x.Priority).HasMaxLength(10);
        policies.Property(x => x.Version).IsConcurrencyToken();
        policies.HasOne<User>().WithMany().HasForeignKey(x => x.UpdatedBy).OnDelete(DeleteBehavior.SetNull);
        var cycles = builder.Entity<SupportSlaCycle>();
        cycles.ToTable("SupportSlaCycles");
        cycles.Property(x => x.Priority).HasMaxLength(10);
        cycles.HasIndex(x => new { x.TicketId, x.Number }).IsUnique();
        cycles.HasIndex(x => new { x.ResolvedAt, x.ResolutionDueAt });
        cycles.HasIndex(x => new { x.FirstResponseAt, x.ResponseDueAt });
        cycles.HasOne<SupportTicket>().WithMany().HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Cascade);
        cycles.HasOne<User>().WithMany().HasForeignKey(x => x.FirstResponderId).OnDelete(DeleteBehavior.SetNull);
        cycles.HasOne<User>().WithMany().HasForeignKey(x => x.ResolvedBy).OnDelete(DeleteBehavior.SetNull);
        var feedback = builder.Entity<SupportTicketFeedback>();
        feedback.ToTable("SupportTicketFeedback", t => t.HasCheckConstraint("ck_support_feedback_rating", "rating BETWEEN 1 AND 5"));
        feedback.Property(x => x.Comment).HasMaxLength(1000);
        feedback.HasIndex(x => new { x.TicketId, x.CycleNumber }).IsUnique();
        feedback.HasOne<SupportTicket>().WithMany().HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Cascade);
        feedback.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        feedback.HasOne<User>().WithMany().HasForeignKey(x => x.StaffId).OnDelete(DeleteBehavior.SetNull);
        var reminders = builder.Entity<SupportSlaReminder>();
        reminders.ToTable("SupportSlaReminders");
        reminders.Property(x => x.Kind).HasMaxLength(30);
        reminders.HasIndex(x => new { x.CycleId, x.Kind, x.RecipientId }).IsUnique();
        reminders.HasIndex(x => new { x.SentAt, x.CancelledAt, x.RetryAt });
        reminders.HasOne<SupportSlaCycle>().WithMany().HasForeignKey(x => x.CycleId).OnDelete(DeleteBehavior.Cascade);
        reminders.HasOne<User>().WithMany().HasForeignKey(x => x.RecipientId).OnDelete(DeleteBehavior.Cascade);
    }
}

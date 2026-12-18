using Microsoft.EntityFrameworkCore;
using MoveVN.Domain.Entities;

namespace MoveVN.Infrastructure.Persistence;

internal static class ViolationReportConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        builder.Entity<Vehicle>().Property(x => x.ModerationHoldReportId).IsConcurrencyToken();
        builder.Entity<Vehicle>().HasOne<ViolationReport>().WithMany()
            .HasForeignKey(x => x.ModerationHoldReportId).OnDelete(DeleteBehavior.Restrict);
        var reports = builder.Entity<ViolationReport>();
        reports.ToTable("ViolationReports");
        reports.Property(x => x.Version).IsConcurrencyToken();
        reports.Property(x => x.TargetType).HasMaxLength(20);
        reports.Property(x => x.TargetLabel).HasMaxLength(200);
        reports.Property(x => x.Reason).HasMaxLength(40);
        reports.Property(x => x.Description).HasMaxLength(4000);
        reports.Property(x => x.Status).HasMaxLength(20);
        reports.Property(x => x.Decision).HasMaxLength(30);
        reports.Property(x => x.Resolution).HasMaxLength(2000);
        reports.Property(x => x.ChatMessageId).HasMaxLength(24);
        reports.HasIndex(x => new { x.ReporterId, x.ChatMessageId }).IsUnique()
            .HasFilter("chat_message_id IS NOT NULL");
        reports.HasIndex(x => new { x.ReporterId, x.TargetType, x.TargetId }).IsUnique()
            .HasFilter("chat_message_id IS NULL AND status IN ('Open', 'InReview')");
        reports.HasIndex(x => new { x.Status, x.CreatedAt });
        reports.HasIndex(x => new { x.AssignedTo, x.Status });
        reports.HasOne<User>().WithMany().HasForeignKey(x => x.ReporterId).OnDelete(DeleteBehavior.Restrict);
        reports.HasOne<User>().WithMany().HasForeignKey(x => x.AssignedTo).OnDelete(DeleteBehavior.Restrict);
        var events = builder.Entity<ViolationReportEvent>();
        events.ToTable("ViolationReportEvents");
        events.Property(x => x.Note).HasMaxLength(4000);
        events.HasIndex(x => new { x.ReportId, x.CreatedAt });
        events.HasOne<ViolationReport>().WithMany().HasForeignKey(x => x.ReportId).OnDelete(DeleteBehavior.Restrict);
        events.HasOne<User>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict);
    }
}

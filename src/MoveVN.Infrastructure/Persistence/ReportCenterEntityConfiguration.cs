using Microsoft.EntityFrameworkCore;
using MoveVN.Domain.Entities;

namespace MoveVN.Infrastructure.Persistence;

internal static class ReportCenterEntityConfiguration
{
    public static void Configure(ModelBuilder builder)
    {
        var templates = builder.Entity<ReportTemplate>();
        templates.ToTable("ReportTemplates");
        templates.Property(x => x.Name).HasMaxLength(100);
        templates.HasIndex(x => new { x.CreatedBy, x.UpdatedAt });
        templates.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedBy).OnDelete(DeleteBehavior.Restrict);

        var schedules = builder.Entity<ReportSchedule>();
        schedules.ToTable("ReportSchedules");
        schedules.Property(x => x.Name).HasMaxLength(100);
        schedules.Property(x => x.Frequency).HasMaxLength(20);
        schedules.HasIndex(x => new { x.Enabled, x.NextRunAt });
        schedules.HasIndex(x => x.CreatedBy);
        schedules.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedBy).OnDelete(DeleteBehavior.Restrict);
        schedules.HasOne<ReportTemplate>().WithMany().HasForeignKey(x => x.TemplateId).OnDelete(DeleteBehavior.Restrict);

        var jobs = builder.Entity<ReportExportJob>();
        jobs.ToTable("ReportExportJobs");
        jobs.Property(x => x.Name).HasMaxLength(100);
        jobs.Property(x => x.Kind).HasMaxLength(20);
        jobs.Property(x => x.Status).HasMaxLength(20);
        jobs.Property(x => x.Error).HasMaxLength(500);
        jobs.Property(x => x.FileName).HasMaxLength(180);
        jobs.HasIndex(x => new { x.CreatedBy, x.CreatedAt });
        jobs.HasIndex(x => new { x.Status, x.LeaseUntil });
        jobs.HasIndex(x => x.ExpiresAt);
        jobs.HasIndex(x => new { x.ScheduleId, x.ScheduledFor }).IsUnique().HasFilter("schedule_id IS NOT NULL");
        jobs.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedBy).OnDelete(DeleteBehavior.Restrict);
        jobs.HasOne<ReportSchedule>().WithMany().HasForeignKey(x => x.ScheduleId).OnDelete(DeleteBehavior.SetNull);
    }
}

using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.SupportQuality;
using MoveVN.Application.Modules.SupportTickets.DTOs;

namespace MoveVN.Tests;

public class SupportQualityTests
{
    [Fact]
    public async Task Closing_preserves_resolution_and_a_reopen_request_starts_no_sla_until_accepted()
    {
        await using var f = new SupportQualityFixture();
        await f.InitializeAsync();
        var ticket = await f.AddTicketAsync();
        f.Clock.UtcNow = f.Clock.UtcNow.AddMinutes(20);
        var resolved = await f.Tickets.UpdateStatusAsync(ticket.Id, 2, new() { Status = "Resolved" });
        f.Clock.UtcNow = f.Clock.UtcNow.AddMinutes(40);
        var closed = await f.Tickets.UpdateStatusAsync(ticket.Id, 2, new() { Status = "Closed" });
        Assert.Equal(resolved.ResolvedAt, closed.ResolvedAt);
        Assert.Equal(f.Clock.UtcNow, closed.ClosedAt);
        Assert.Equal(closed.ResolvedAt, (await f.Db.SupportSlaCycles.SingleAsync()).ResolvedAt);
        await Assert.ThrowsAsync<MoveVN.Application.Common.Exceptions.AppException>(() =>
            f.Tickets.RequestReopenAsync(ticket.Id, 5, new("The customer is still waiting for a refund.")));

        var requested = await f.Tickets.RequestReopenAsync(ticket.Id, 4, new("The customer is still waiting for a refund."));
        Assert.Equal("Closed", requested.Status);
        Assert.NotNull(requested.ReopenRequestedAt);
        Assert.Equal(1, await f.Db.SupportSlaCycles.CountAsync());
        await f.Tickets.RequestReopenAsync(ticket.Id, 4, new("The customer is still waiting for a refund."));
        Assert.Equal(1, await f.Db.TicketMessages.CountAsync());

        f.Clock.UtcNow = f.Clock.UtcNow.AddMinutes(15);
        var reopened = await f.Tickets.UpdateStatusAsync(ticket.Id, 2,
            new() { Status = "InProgress", ExpectedReopenRequestedAt = requested.ReopenRequestedAt });
        Assert.Null(reopened.ReopenRequestedAt);
        Assert.Null(reopened.ClosedAt);
        Assert.Null(reopened.ResolvedAt);
        var cycles = await f.Db.SupportSlaCycles.OrderBy(cycle => cycle.Number).ToListAsync();
        Assert.Equal(2, cycles.Count);
        Assert.Equal(resolved.ResolvedAt, cycles[0].ResolvedAt);
        Assert.Equal(f.Clock.UtcNow, cycles[1].StartedAt);
    }

    [Fact]
    public async Task Creation_integrates_tracking_and_reply_measurements_rollback_with_the_ticket_transaction()
    {
        await using var f = new SupportQualityFixture(); await f.InitializeAsync();
        var created = await f.Tickets.CreateAsync(new() { Subject = "A new ticket", Category = "Booking", Message = "Customer request", Priority = "Normal" }, 4);
        Assert.Equal(1, await f.Db.SupportSlaCycles.CountAsync()); Assert.Equal(1, await f.Db.TicketMessages.CountAsync());
        var initial = await f.Db.SupportSlaCycles.AsNoTracking().SingleAsync(); Assert.Equal(created.CreatedAt, initial.StartedAt);
        f.Db.ChangeTracker.Clear(); f.Clock.UtcNow = created.CreatedAt.AddMinutes(10);
        await using (var lease = await f.Tracker.BeginAsync(created.Id, default))
        {
            var ticket = await f.Db.SupportTickets.SingleAsync(x => x.Id == created.Id);
            await f.Tracker.HumanResponseAsync(ticket, 2, default); await f.Db.SaveChangesAsync();
            // No commit: simulate a failure in the ticket operation after staging the measurement.
        }
        f.Db.ChangeTracker.Clear(); Assert.Null((await f.Db.SupportSlaCycles.AsNoTracking().SingleAsync()).FirstResponseAt);
    }
    [Theory]
    [InlineData(-1, "Pending")]
    [InlineData(0, "DueSoon")]
    [InlineData(15, "DueSoon")]
    [InlineData(16, "Overdue")]
    public void Boundaries(int offset, string expected)
    {
        var due = DateTime.UtcNow;
        Assert.Equal(expected, SupportQualityRules.State(due, null, due.AddMinutes(offset - 15), 15));
    }
    [Fact]
    public async Task Customer_and_AI_messages_do_not_count_but_first_human_response_does()
    {
        await using var f = new SupportQualityFixture(); await f.InitializeAsync(); var ticket = await f.AddTicketAsync();
        await f.Tickets.AddMessageAsync(ticket.Id, 4, false, new() { Message = "More information" });
        Assert.Null((await f.Db.SupportSlaCycles.SingleAsync()).FirstResponseAt);
        f.Clock.UtcNow = f.Clock.UtcNow.AddMinutes(30);
        await f.Tickets.AddMessageAsync(ticket.Id, 2, true, new() { Message = "Human reply" });
        var cycle = await f.Db.SupportSlaCycles.SingleAsync(); var first = cycle.FirstResponseAt;
        Assert.Equal(f.Clock.UtcNow, first); Assert.Equal(2, cycle.FirstResponderId);
        f.Clock.UtcNow = f.Clock.UtcNow.AddMinutes(10);
        await f.Tickets.AddMessageAsync(ticket.Id, 3, true, new() { Message = "Second human reply" });
        Assert.Equal(first, (await f.Db.SupportSlaCycles.SingleAsync()).FirstResponseAt);
        var quality = await f.Service.TicketAsync(ticket.Id, 4, false, default);
        Assert.Equal("Met", quality.Cycles[0].ResponseState); Assert.Equal(30, quality.Cycles[0].ResponseMinutes);
    }
    [Fact]
    public async Task Policy_changes_keep_existing_deadlines_and_reopen_keeps_history()
    {
        await using var f = new SupportQualityFixture(); await f.InitializeAsync(); var ticket = await f.AddTicketAsync();
        var due = (await f.Db.SupportSlaCycles.SingleAsync()).ResponseDueAt;
        var policy = (await f.Service.PoliciesAsync(default)).Single(x => x.Priority == "Normal");
        await f.Service.SavePolicyAsync(1, "Normal", new(true, 180, 360, 30, policy.Version), default);
        Assert.Equal(due, (await f.Db.SupportSlaCycles.SingleAsync()).ResponseDueAt);
        f.Clock.UtcNow = f.Clock.UtcNow.AddMinutes(90);
        await f.Tickets.UpdateStatusAsync(ticket.Id, 2, new() { Status = "Resolved" });
        var old = await f.Db.SupportSlaCycles.SingleAsync(); Assert.Equal(f.Clock.UtcNow, old.ResolvedAt);
        await f.Tickets.UpdateStatusAsync(ticket.Id, 2, new() { Status = "Closed" });
        Assert.Equal(old.ResolvedAt, (await f.Db.SupportSlaCycles.SingleAsync()).ResolvedAt);
        await f.Tickets.UpdateStatusAsync(ticket.Id, 2, new() { Status = "Open" });
        var cycles = await f.Db.SupportSlaCycles.OrderBy(x => x.Number).ToListAsync();
        Assert.Equal(2, cycles.Count); Assert.Equal(f.Clock.UtcNow.AddMinutes(180), cycles[1].ResponseDueAt);
        Assert.Null(cycles[1].FirstResponseAt); Assert.NotNull(cycles[0].ResolvedAt);
    }
    [Fact]
    public async Task Legacy_tickets_are_not_backfilled_as_overdue_but_can_start_a_reopened_cycle()
    {
        await using var f = new SupportQualityFixture(); await f.InitializeAsync(); var t = await f.AddTicketAsync(created: f.Clock.UtcNow.AddDays(-10));
        await f.Processor.TickAsync(default);
        Assert.Empty(await f.Db.SupportSlaCycles.ToListAsync()); Assert.Empty(f.Notifications.Requests);
        await f.Tickets.UpdateStatusAsync(t.Id, 2, new() { Status = "Resolved" });
        await f.Tickets.UpdateStatusAsync(t.Id, 2, new() { Status = "Open" });
        Assert.Equal(f.Clock.UtcNow, (await f.Db.SupportSlaCycles.SingleAsync()).StartedAt);
    }
    [Fact]
    public async Task Worker_enrolls_new_handoff_without_inventing_first_response()
    {
        await using var f = new SupportQualityFixture(); await f.InitializeAsync(); var t = await f.AddTicketAsync(false, null);
        f.Db.TicketMessages.Add(new() { TicketId = t.Id, SenderId = 4, Message = "AI handoff summary", CreatedAt = f.Clock.UtcNow }); await f.Db.SaveChangesAsync();
        await f.Processor.TickAsync(default);
        Assert.Null((await f.Db.SupportSlaCycles.SingleAsync()).FirstResponseAt);
        Assert.True((await f.Service.TicketAsync(t.Id, 4, false, default)).Tracked);
    }
    [Fact]
    public async Task Feedback_is_owner_only_closed_only_immutable_per_cycle()
    {
        await using var f = new SupportQualityFixture(); await f.InitializeAsync(); var t = await f.AddTicketAsync();
        Assert.Equal(409, (await Assert.ThrowsAsync<SupportQualityException>(() => f.Service.RateAsync(t.Id, 4, new(5, "Fine"), default))).StatusCode);
        await f.Tickets.UpdateStatusAsync(t.Id, 2, new() { Status = "Resolved" });
        Assert.Equal(404, (await Assert.ThrowsAsync<SupportQualityException>(() => f.Service.RateAsync(t.Id, 5, new(5, null), default))).StatusCode);
        Assert.Equal(400, (await Assert.ThrowsAsync<SupportQualityException>(() => f.Service.RateAsync(t.Id, 4, new(6, null), default))).StatusCode);
        var feedback = await f.Service.RateAsync(t.Id, 4, new(4, " Good support "), default);
        Assert.Equal("Good support", feedback.Comment);
        Assert.Equal(409, (await Assert.ThrowsAsync<SupportQualityException>(() => f.Service.RateAsync(t.Id, 4, new(1, null), default))).StatusCode);
        Assert.False((await f.Service.TicketAsync(t.Id, 4, false, default)).CanRate);
        await f.Tickets.UpdateStatusAsync(t.Id, 2, new() { Status = "Open" });
        await f.Tickets.UpdateStatusAsync(t.Id, 3, new() { Status = "Resolved" });
        Assert.True((await f.Service.TicketAsync(t.Id, 4, false, default)).CanRate);
        await f.Service.RateAsync(t.Id, 4, new(5, null), default);
        Assert.Equal(2, await f.Db.SupportTicketFeedback.CountAsync());
    }
    [Fact]
    public async Task Queue_is_paginated_filters_deadlines_and_cannot_leak_other_staff_work()
    {
        await using var f = new SupportQualityFixture(); await f.InitializeAsync();
        for (var i = 0; i < 12; i++) await f.AddTicketAsync();
        await f.AddTicketAsync(staff: 3); await f.AddTicketAsync(staff: null);
        f.Clock.UtcNow = f.Clock.UtcNow.AddMinutes(46);
        var queue = await f.Service.QueueAsync(2, false, new() { State = "DueSoon", StaffId = 3 }, default);
        Assert.Equal(12, queue.TotalCount); Assert.Equal(10, queue.Items.Count); Assert.All(queue.Items, x => Assert.Equal(2, x.StaffId));
        Assert.Equal(2, (await f.Service.QueueAsync(2, false, new() { Page = 2 }, default)).Items.Count);
        Assert.Equal(1, (await f.Service.QueueAsync(1, true, new() { Unassigned = true }, default)).TotalCount);
        f.Clock.UtcNow = f.Clock.UtcNow.AddMinutes(15);
        Assert.Equal(14, (await f.Service.QueueAsync(1, true, new() { State = "Overdue" }, default)).TotalCount);
        Assert.Equal(0, (await f.Service.QueueAsync(1, true, new() { State = "DueSoon" }, default)).TotalCount);
    }
    [Fact]
    public async Task Reminder_is_once_per_threshold_and_recipient_and_stops_after_resolution()
    {
        await using var f = new SupportQualityFixture(); await f.InitializeAsync(); var t = await f.AddTicketAsync();
        f.Clock.UtcNow = f.Clock.UtcNow.AddMinutes(46); await f.Processor.TickAsync(default); await f.Processor.TickAsync(default);
        Assert.Single(f.Notifications.Requests); Assert.Equal(2, f.Notifications.Requests[0].UserId);
        f.Clock.UtcNow = f.Clock.UtcNow.AddMinutes(15); await f.Processor.TickAsync(default); await f.Processor.TickAsync(default);
        Assert.Equal(3, f.Notifications.Requests.Count); Assert.Equal(3, await f.Db.SupportSlaReminders.CountAsync(x => x.SentAt != null));
        await f.Tickets.UpdateStatusAsync(t.Id, 2, new() { Status = "Resolved" }); f.Notifications.Requests.Clear();
        f.Clock.UtcNow = f.Clock.UtcNow.AddHours(4); await f.Processor.TickAsync(default);
        Assert.Empty(f.Notifications.Requests);
    }
    [Fact]
    public async Task Failed_delivery_retries_and_obsolete_warning_is_cancelled()
    {
        await using var f = new SupportQualityFixture(); await f.InitializeAsync(); var t = await f.AddTicketAsync();
        f.Notifications.Fail = true; f.Clock.UtcNow = f.Clock.UtcNow.AddMinutes(46); await f.Processor.TickAsync(default);
        var pending = await f.Db.SupportSlaReminders.SingleAsync(); Assert.Null(pending.SentAt); Assert.NotNull(pending.RetryAt);
        f.Notifications.Fail = false; f.Clock.UtcNow = f.Clock.UtcNow.AddMinutes(3); await f.Processor.TickAsync(default);
        Assert.Single(f.Notifications.Requests);
        f.Notifications.Requests.Clear(); f.Notifications.Fail = true;
        f.Clock.UtcNow = f.Clock.UtcNow.AddMinutes(12); await f.Processor.TickAsync(default);
        f.Notifications.Fail = false; await f.Tickets.AddMessageAsync(t.Id, 2, true, new() { Message = "Handled now" }); f.Notifications.Requests.Clear();
        f.Clock.UtcNow = f.Clock.UtcNow.AddMinutes(3); await f.Processor.TickAsync(default);
        Assert.Empty(f.Notifications.Requests); Assert.Equal(2, await f.Db.SupportSlaReminders.CountAsync(x => x.CancelledAt != null));
    }
    [Fact]
    public async Task Empty_report_has_null_rates_and_reports_use_Vietnam_creation_cohort()
    {
        await using var f = new SupportQualityFixture(); await f.InitializeAsync();
        var empty = await f.Service.ReportAsync(1, true, new(), default); Assert.Null(empty.Summary.ResponseMetPercent); Assert.Null(empty.Summary.AverageRating);
        var t = await f.AddTicketAsync();
        f.Clock.UtcNow = f.Clock.UtcNow.AddMinutes(30); await f.Tickets.AddMessageAsync(t.Id, 2, true, new() { Message = "Reply" });
        f.Clock.UtcNow = f.Clock.UtcNow.AddMinutes(100); await f.Tickets.UpdateStatusAsync(t.Id, 3, new() { Status = "Resolved" });
        await f.Service.RateAsync(t.Id, 4, new(5, null), default);
        var report = await f.Service.ReportAsync(1, true, new() { FromDate = new(2026, 10, 9), ToDate = new(2026, 10, 9) }, default);
        Assert.Equal(100, report.Summary.ResponseMetPercent); Assert.Equal(0, report.Summary.ResolutionMetPercent);
        Assert.Equal(30, report.Summary.AverageResponseMinutes); Assert.Equal(130, report.Summary.AverageResolutionMinutes);
        Assert.Equal(5, report.Summary.AverageRating); Assert.Equal(1, report.Staff.Single(x => x.Id == 2).Responses);
        Assert.Equal(1, report.Staff.Single(x => x.Id == 3).Resolutions); Assert.Equal(1, report.Staff.Single(x => x.Id == 3).Ratings);
        var staff = await f.Service.ReportAsync(2, false, new() { StaffId = 3 }, default);
        Assert.Equal(1, staff.Summary.Responses); Assert.Equal(0, staff.Summary.Resolutions); Assert.All(staff.Staff, x => Assert.Equal(2, x.Id));
    }
    [Fact]
    public async Task Finished_without_human_reply_is_failure_not_pending_and_policy_edit_checks_version()
    {
        await using var f = new SupportQualityFixture(); await f.InitializeAsync(); var t = await f.AddTicketAsync();
        await f.Tickets.UpdateStatusAsync(t.Id, 2, new() { Status = "Resolved" });
        Assert.Equal("Unanswered", (await f.Service.TicketAsync(t.Id, 4, false, default)).Cycles[0].ResponseState);
        Assert.Equal(0, (await f.Service.ReportAsync(1, true, new(), default)).Summary.ResponseMetPercent);
        Assert.Equal(409, (await Assert.ThrowsAsync<SupportQualityException>(() => f.Service.SavePolicyAsync(1, "Normal", new(true, 60, 120, 10, Guid.NewGuid()), default))).StatusCode);
        var p = (await f.Service.PoliciesAsync(default)).Single(x => x.Priority == "Normal");
        Assert.Equal(400, (await Assert.ThrowsAsync<SupportQualityException>(() => f.Service.SavePolicyAsync(1, "Normal", new(true, 120, 60, 10, p.Version), default))).StatusCode);
    }
    [Fact]
    public async Task Disabled_policy_skips_new_tickets_but_preserves_existing_and_reopened_tracking()
    {
        await using var f = new SupportQualityFixture(); await f.InitializeAsync(); var t = await f.AddTicketAsync();
        var p = (await f.Service.PoliciesAsync(default)).Single(x => x.Priority == "Normal");
        await f.Service.SavePolicyAsync(1, "Normal", new(false, 60, 120, 15, p.Version), default);
        var untracked = await f.AddTicketAsync(); Assert.False((await f.Service.TicketAsync(untracked.Id, 4, false, default)).Tracked);
        await f.Tickets.UpdateStatusAsync(t.Id, 2, new() { Status = "Resolved" }); await f.Tickets.UpdateStatusAsync(t.Id, 2, new() { Status = "Open" });
        Assert.Equal(2, await f.Db.SupportSlaCycles.CountAsync());
    }
    [Fact]
    public async Task Reenabling_policy_does_not_enroll_tickets_from_disabled_period()
    {
        await using var f = new SupportQualityFixture(); await f.InitializeAsync();
        var existing = await f.AddTicketAsync();
        var p = (await f.Service.PoliciesAsync(default)).Single(x => x.Priority == "Normal");
        await f.Service.SavePolicyAsync(1, "Normal", new(false, 60, 120, 15, p.Version), default);
        f.Clock.UtcNow = f.Clock.UtcNow.AddMinutes(10);
        var disabled = await f.AddTicketAsync();
        f.Clock.UtcNow = f.Clock.UtcNow.AddMinutes(10);
        p = (await f.Service.PoliciesAsync(default)).Single(x => x.Priority == "Normal");
        await f.Service.SavePolicyAsync(1, "Normal", new(true, 60, 120, 15, p.Version), default);
        await f.Processor.TickAsync(default);
        Assert.False((await f.Service.TicketAsync(disabled.Id, 4, false, default)).Tracked);
        Assert.True((await f.Service.TicketAsync(existing.Id, 4, false, default)).Tracked);
        var fresh = await f.AddTicketAsync();
        Assert.True((await f.Service.TicketAsync(fresh.Id, 4, false, default)).Tracked);
    }
    [Fact]
    public async Task Extreme_dates_return_validation_errors_instead_of_overflow()
    {
        await using var f = new SupportQualityFixture(); await f.InitializeAsync();
        Assert.Equal(400, (await Assert.ThrowsAsync<SupportQualityException>(() => f.Service.QueueAsync(1, true,
            new() { FromDate = DateOnly.MinValue }, default))).StatusCode);
        Assert.Equal(400, (await Assert.ThrowsAsync<SupportQualityException>(() => f.Service.ReportAsync(1, true,
            new() { ToDate = DateOnly.MaxValue }, default))).StatusCode);
    }
    [Fact]
    public async Task Tracker_joins_existing_transaction_without_committing_its_owner()
    {
        await using var f = new SupportQualityFixture(); await f.InitializeAsync(); var t = await f.AddTicketAsync();
        await using (var transaction = await f.Db.Database.BeginTransactionAsync())
        {
            await using var lease = await f.Tracker.BeginAsync(t.Id, default);
            await f.Tracker.HumanResponseAsync(t, 2, default);
            await f.Db.SaveChangesAsync(); await lease.CommitAsync(default);
            Assert.Same(transaction, f.Db.Database.CurrentTransaction);
            await transaction.RollbackAsync();
        }
        f.Db.ChangeTracker.Clear();
        Assert.Null((await f.Db.SupportSlaCycles.SingleAsync()).FirstResponseAt);
    }
}

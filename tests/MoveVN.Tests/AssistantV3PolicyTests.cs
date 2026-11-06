using FluentAssertions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Modules.CmsPages.Services;
using MoveVN.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Tests;

public class AssistantV3PolicyTests
{
    [Fact]
    public async Task Concurrent_page_edits_cannot_overwrite_an_existing_citation_version()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var first = new AppDbContext(options);
        first.CmsPages.Add(Page(15)); await first.SaveChangesAsync();
        await using var second = new AppDbContext(options);
        var stale = await second.CmsPages.SingleAsync();
        var current = await first.CmsPages.SingleAsync();
        current.Content = "First committed edit"; await first.SaveChangesAsync();
        stale.Content = "Concurrent stale edit";
        var conflict = await FluentActions.Awaiting(() => second.SaveChangesAsync()).Should().ThrowAsync<MoveVN.Application.Common.Exceptions.AppException>();
        conflict.Which.ErrorCode.Should().Be(MoveVN.Application.Common.Errors.ErrorCode.CMS_PAGE_VERSION_CONFLICT);
        await using var verify = new AppDbContext(options);
        (await verify.CmsPages.SingleAsync()).Content.Should().Be("First committed edit");
        (await verify.CmsPolicyRevisions.SingleAsync(r => r.Version == 2)).SnapshotJson.Should().Contain("First committed edit");
    }

    [Fact]
    public async Task Editing_or_deleting_page_retains_immutable_citation_revisions()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var page = Page(11); page.Content = "Original requirement";
        db.CmsPages.Add(page); await db.SaveChangesAsync();
        page.Content = "Revised requirement"; await db.SaveChangesAsync();
        page.Version.Should().Be(2);
        db.CmsPolicyRevisions.Count().Should().Be(2);
        db.CmsPolicyRevisions.Single(r => r.Version == 1).SnapshotJson.Should().Contain("Original requirement");
        db.CmsPages.Remove(page); await db.SaveChangesAsync();
        db.CmsPolicyRevisions.Count().Should().Be(2);
        db.CmsPolicyRevisions.First().ContentHash = "tampered";
        await FluentActions.Awaiting(() => db.SaveChangesAsync()).Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public void Effective_revision_supersedes_explicit_predecessor_but_future_revision_does_not()
    {
        var now = DateTime.UtcNow;
        var old = Page(1); var next = Page(2); next.SupersedesPageId = 1; next.EffectiveFromUtc = now.AddDays(1);
        CmsPolicyResolver.Resolve([old, next], now).Should().ContainSingle().Which.Id.Should().Be(1);
        CmsPolicyResolver.Resolve([old, next], now.AddDays(2)).Should().ContainSingle().Which.Id.Should().Be(2);
    }
    [Fact]
    public void Conflicting_effective_policies_are_rejected_without_newest_heuristic()
    {
        var action = () => CmsPolicyResolver.Resolve([Page(1), Page(2)], DateTime.UtcNow);
        action.Should().Throw<AssistantProviderException>().Which.Code.Should().Be("AI_POLICY_CONFLICT");
    }
    [Fact]
    public void Supersession_cycles_are_conflicts_instead_of_silently_erasing_all_evidence()
    {
        var first = Page(1); var second = Page(2);
        first.SupersedesPageId = 2; second.SupersedesPageId = 1;
        var action = () => CmsPolicyResolver.Resolve([first, second], DateTime.UtcNow);
        action.Should().Throw<AssistantProviderException>().Which.Code.Should().Be("AI_POLICY_CONFLICT");
    }
    [Fact]
    public void Unrelated_legacy_pages_do_not_conflict_and_scopes_are_filtered()
    {
        var first = Page(1); first.PolicyKey = null;
        var second = Page(2); second.PolicyKey = null;
        var owner = Page(3); owner.PolicyScope = "owner";
        CmsPolicyResolver.Resolve([first, second, owner], DateTime.UtcNow).Select(p => p.Id).Should().Equal(1, 2);
    }
    private static CmsPage Page(int id) => new() { Id = id, PolicyKey = "rental-documents", PolicyScope = "public", IsActive = true, Status = CmsPageStatus.Published };
}

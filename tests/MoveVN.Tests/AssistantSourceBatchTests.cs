using System.Data.Common;
using System.Reflection;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class AssistantSourceBatchTests
{
    [Theory]
    [InlineData("current")]
    [InlineData("inactive")]
    [InlineData("unpublished")]
    [InlineData("version")]
    [InlineData("excerpt")]
    [InlineData("expired")]
    [InlineData("future")]
    public async Task Source_validation_uses_one_query_and_still_checks_every_citation(string scenario)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var queries = new QueryCounter();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection).AddInterceptors(queries).Options);
        await db.Database.EnsureCreatedAsync();
        var pages = Enumerable.Range(1, 6).Select(id => new CmsPage
        {
            Id = id, Slug = $"policy-{id}", Title = $"Policy {id}", Content = $"Current evidence {id}.",
            IsActive = true, Status = "PUBLISHED", Version = 1
        }).ToList();
        var last = pages[^1];
        switch (scenario)
        {
            case "inactive": last.IsActive = false; break;
            case "unpublished": last.Status = "DRAFT"; break;
            case "version": last.Version = 2; break;
            case "excerpt": last.Content = "Different content."; break;
            case "expired": last.EffectiveToUtc = DateTime.UtcNow.AddDays(-1); break;
            case "future": last.EffectiveFromUtc = DateTime.UtcNow.AddDays(1); break;
        }
        db.CmsPages.AddRange(pages);
        await db.SaveChangesAsync();
        queries.Reads = 0;
        var sources = Enumerable.Range(1, 6).Select(id => new AssistantSource(id, 1, $"Policy {id}", $"policy-{id}", $"Current evidence {id}.")).ToList();
        List<AgentScratch> scratch = [new("lookup", "policies.search", JsonSerializer.SerializeToElement(new { }), ToolEnvelope.Success(new { sources }))];
        var citations = sources.Select(source => new AssistantSourceReference(source.Id, source.Version)).ToList();
        var agent = new AgentOrchestrator(db, null!, null!, null!, null!, null!);
        var method = typeof(AgentOrchestrator).GetMethod("SourcesAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var validation = (Task<List<AssistantSource>>)method.Invoke(agent, [scratch, citations, CancellationToken.None])!;
        if (scenario == "current") Assert.Equal(6, (await validation).Count);
        else Assert.Equal("AI_INVALID_SOURCE", (await Assert.ThrowsAsync<AssistantProviderException>(() => validation)).Code);
        Assert.Equal(1, queries.Reads);
    }

    private sealed class QueryCounter : DbCommandInterceptor
    {
        public int Reads;
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("CmsPages", StringComparison.Ordinal)) Reads++;
            return ValueTask.FromResult(result);
        }
    }
}

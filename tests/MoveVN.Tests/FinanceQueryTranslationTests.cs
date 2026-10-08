using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Finance.DTOs;
using MoveVN.Application.Modules.Finance.Services;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public class FinanceQueryTranslationTests
{
    public static IEnumerable<object?[]> DetailCases() =>
        from kind in FinanceService.DetailKinds
        from keyword in new string?[] { null, "Duy", "999", "BK-88" }
        select new object?[] { kind, keyword };

    [Theory]
    [MemberData(nameof(DetailCases))]
    public void DetailsAndTotalsTranslateToPostgresSqlForEveryListAndSearch(string kind, string? keyword)
    {
        // SQL compilation uses the real provider without connecting to any database.
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=finance_translation_test;Username=test;Password=test").Options);
        var request = new FinanceDetailRequest { Kind = kind, Keyword = keyword,
            TransactionType = kind == "transactions" ? "Refund" : null, Page = 2, PageSize = 20 };
        var from = new DateTime(2026, 10, 6, 17, 0, 0, DateTimeKind.Utc);
        var query = new FinanceReadRepository(db).BuildDetailsQuery(request, from, from.AddDays(1));
        var totals = FinanceReadRepository.BuildTotalsQuery(query, kind).ToQueryString();
        var items = query.OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id)
            .Skip(20).Take(20).ToQueryString();
        totals.Should().Contain("SELECT").And.Contain("sum(");
        items.Should().Contain("SELECT").And.Contain("ORDER BY").And.Contain("LIMIT").And.Contain("OFFSET");
    }
}

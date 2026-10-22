using FluentAssertions;
using MoveVN.Application.Common.Helpers;
using Xunit;

namespace MoveVN.Tests;

public sealed class A1GrandfatherRuleTests
{
    [Theory]
    // A1 cũ (trước 2025) thuê xe A dưới 175cc: cho qua.
    [InlineData("A1", "2020-05-10", "A", 155, true)]
    [InlineData("A1", "2024-12-31", "A", 174, true)]
    [InlineData("b", "2019-01-01", "A", 150, false)] // B không thuộc diện ông nội A1.
    [InlineData("A1_LEGACY", null, "A", 155, true)] // Mã cũ mặc định là bằng cũ.
    [InlineData("A1_CŨ", null, "A", 160, true)]
    // A1 mới (từ 2025) hoặc không rõ ngày cấp: chặn.
    [InlineData("A1", "2025-01-01", "A", 155, false)]
    [InlineData("A1", "2026-03-20", "A", 150, false)]
    [InlineData("A1", null, "A", 155, false)]
    // Xe từ 175cc trở lên: A1 cũ cũng không được.
    [InlineData("A1", "2020-05-10", "A", 175, false)]
    [InlineData("A1", "2020-05-10", "A", 300, false)]
    [InlineData("A1", "2020-05-10", "A", null, false)]
    // Không áp cho yêu cầu khác A.
    [InlineData("B", "2020-05-10", "B", 150, false)]
    [InlineData("A1", "2020-05-10", "A1", 125, false)]
    public void IsEligible_CoversOldA1Transition(
        string held, string? issueDate, string required, int? cc, bool expected)
    {
        var date = issueDate is null ? (DateOnly?)null : DateOnly.Parse(issueDate);

        A1GrandfatherRule.IsEligible(held, date, required, cc).Should().Be(expected);
    }

    [Theory]
    // Bằng không thời hạn (chỉ có ở bằng cấp trước 2025) được thuê xe dưới 175cc
    // mà không cần ngày cấp.
    [InlineData("A1", null, "Unlimited", "A", 155, true)]
    [InlineData("A1", null, "unlimited", "A", 160, true)]
    [InlineData("A1", null, "FixedDate", "A", 155, false)]
    [InlineData("A1", null, null, "A", 155, false)]
    [InlineData("A1", null, "Unlimited", "A", 300, false)]
    [InlineData("A1", null, "Unlimited", "B", 155, false)]
    [InlineData("B", null, "Unlimited", "A", 150, false)]
    public void IsEligible_UnlimitedExpiryCountsAsOldLicense(
        string held, string? issueDate, string? expiryStatus, string required, int? cc, bool expected)
    {
        var date = issueDate is null ? (DateOnly?)null : DateOnly.Parse(issueDate);

        A1GrandfatherRule.IsEligible(held, date, expiryStatus, required, cc).Should().Be(expected);
    }

    [Theory]
    [InlineData("150cc", 150)]
    [InlineData("174cc", 174)]
    [InlineData("155 cc", 155)]
    [InlineData("Electric 7kW", null)]
    [InlineData(null, null)]
    [InlineData("", null)]
    public void ParseEngineCc_ParsesCcOnly(string? raw, int? expected)
    {
        A1GrandfatherRule.ParseEngineCc(raw).Should().Be(expected);
    }

    [Theory]
    [InlineData("10/05/2020", 2020, 5, 10)]
    [InlineData("2020-05-10", 2020, 5, 10)]
    [InlineData("05/2020", 2020, 5, 1)]
    [InlineData(null, null, null, null)]
    [InlineData("not-a-date", null, null, null)]
    public void ParseIssueDate_AcceptsOcrFormats(string? raw, int? y, int? m, int? d)
    {
        var parsed = A1GrandfatherRule.ParseIssueDate(raw);

        if (y is null)
        {
            parsed.Should().BeNull();
        }
        else
        {
            parsed.Should().Be(new DateOnly(y.Value, m!.Value, d!.Value));
        }
    }
}

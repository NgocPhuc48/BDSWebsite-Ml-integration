using CrawlNotifyE2EChecks.Drivers;

namespace CrawlNotifyE2EChecks.Suites;

public sealed record TestCaseDefinition(
    string Id,
    int Tier,
    string Feature,
    string Title,
    Func<E2ETestContext, TestEvidence, CancellationToken, Task> ExecuteAsync);

public static class AssertEx
{
    public static void True(bool condition, string message)
    {
        if (!condition)
        {
            throw new E2EAssertionException(message);
        }
    }

    public static void False(bool condition, string message) => True(!condition, message);

    public static void Equal<T>(T expected, T actual, string context)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new E2EAssertionException($"{context}: expected '{expected}', got '{actual}'.");
        }
    }

    public static void NotNull(object? value, string context)
    {
        if (value is null)
        {
            throw new E2EAssertionException($"{context}: expected non-null value.");
        }
    }

    public static void Contains(string haystack, string needle, string context)
    {
        if (string.IsNullOrEmpty(haystack) || !haystack.Contains(needle, StringComparison.OrdinalIgnoreCase))
        {
            throw new E2EAssertionException($"{context}: expected text to contain '{needle}'.");
        }
    }

    public static void NotContains(string haystack, string needle, string context)
    {
        if (!string.IsNullOrEmpty(haystack) && haystack.Contains(needle, StringComparison.OrdinalIgnoreCase))
        {
            throw new E2EAssertionException($"{context}: expected text NOT to contain '{needle}'.");
        }
    }
}

public sealed class E2EAssertionException(string message) : Exception(message);

public static class TestCatalog
{
    public static IReadOnlyList<TestCaseDefinition> GetAllCases()
    {
        var all = new List<TestCaseDefinition>(117);
        all.AddRange(Feature01_03_InfraUpgradeTests.GetCases());
        all.AddRange(Feature04_06_CrawlerIntakeTests.GetCases());
        all.AddRange(Feature07_09_MatchingUiTests.GetCases());
        all.AddRange(Feature10_SmtpOutboxTests.GetCases());
        return all;
    }

    public static void ValidateInvariants(IReadOnlyList<TestCaseDefinition> cases)
    {
        AssertEx.Equal(117, cases.Count, "Total catalog case count");

        var uniqueIds = cases.Select(c => c.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        AssertEx.Equal(117, uniqueIds, "Unique test case ID count");

        var tier1 = cases.Where(c => c.Tier == 1).ToList();
        var tier2 = cases.Where(c => c.Tier == 2).ToList();
        var tier3 = cases.Where(c => c.Tier == 3).ToList();
        var tier4 = cases.Where(c => c.Tier == 4).ToList();

        AssertEx.Equal(50, tier1.Count, "Tier 1 total count");
        AssertEx.Equal(50, tier2.Count, "Tier 2 total count");
        AssertEx.Equal(12, tier3.Count, "Tier 3 total count");
        AssertEx.Equal(5, tier4.Count, "Tier 4 total count");

        for (int f = 1; f <= 10; f++)
        {
            var feature = $"F{f}";
            AssertEx.Equal(5, tier1.Count(c => c.Feature == feature), $"Tier 1 count for {feature}");
            AssertEx.Equal(5, tier2.Count(c => c.Feature == feature), $"Tier 2 count for {feature}");
        }
    }
}

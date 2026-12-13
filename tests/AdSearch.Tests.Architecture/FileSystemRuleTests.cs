using AdSearch.Tests.Architecture.TestSupport;

namespace AdSearch.Tests.Architecture;

/// <summary>
/// Design section 3.2: System.IO.File may only appear inside AdSearch.Relay. This is what makes
/// the deletion contract provable rather than aspirational.
/// </summary>
public sealed class FileSystemRuleTests
{
    private const string RelayAssembly = "AdSearch.Relay";

    [Fact]
    public void Only_the_relay_touches_the_file_system()
    {
        var violations = ProductionAssemblies
            .Files()
            .Where(file => !string.Equals(
                System.IO.Path.GetFileNameWithoutExtension(file), RelayAssembly, StringComparison.Ordinal))
            .SelectMany(file => FileSystemUsageScanner
                .FindViolations(file)
                .Select(method => $"{System.IO.Path.GetFileNameWithoutExtension(file)}: {method}"))
            .ToArray();

        Assert.True(
            violations.Length == 0,
            "File-system access outside the relay: " + string.Join(", ", violations));
    }

    [Fact]
    public void The_rule_reports_a_violation_when_one_exists()
    {
        var violations = FileSystemUsageScanner.FindViolations(typeof(FileSystemViolationFixture).Assembly.Location);

        Assert.Contains(
            "AdSearch.Tests.Architecture.TestSupport.FileSystemViolationFixture.Read",
            violations,
            StringComparer.Ordinal);
    }
}

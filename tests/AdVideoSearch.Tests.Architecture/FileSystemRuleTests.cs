using AdVideoSearch.Tests.Architecture.TestSupport;

namespace AdVideoSearch.Tests.Architecture;

/// <summary>
/// Design section 3.2: System.IO.File may only appear inside the relay. This is what makes the
/// deletion contract provable rather than aspirational, and it survives the relay moving into the
/// infrastructure layer as a folder: the rule is the namespace, not the assembly.
/// </summary>
public sealed class FileSystemRuleTests
{
    private const string RelayNamespace = "AdVideoSearch.Infrastructure.Relay.";

    [Fact]
    public void Only_the_relay_touches_the_file_system()
    {
        var violations = ProductionAssemblies
            .Files()
            .SelectMany(file => FileSystemUsageScanner
                .FindViolations(file)
                .Where(method => !method.StartsWith(RelayNamespace, StringComparison.Ordinal))
                .Select(method => $"{Path.GetFileNameWithoutExtension(file)}: {method}"))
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
            "AdVideoSearch.Tests.Architecture.TestSupport.FileSystemViolationFixture.Read",
            violations,
            StringComparer.Ordinal);
    }
}

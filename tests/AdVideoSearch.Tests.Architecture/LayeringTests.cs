using System.Reflection;
using System.Runtime.CompilerServices;

namespace AdVideoSearch.Tests.Architecture;

/// <summary>
/// The layering, written down as tests. Each rule reads the built assemblies and the source tree, so
/// breaking it turns the build red instead of being caught in review. No rule here is a style opinion:
/// every one of them is a dependency the design does not allow.
/// </summary>
public sealed class LayeringTests
{
    private const string Domain = "AdVideoSearch.Domain";
    private const string Application = "AdVideoSearch.Application";
    private const string Infrastructure = "AdVideoSearch.Infrastructure";
    private const string Api = "AdVideoSearch.Api";
    private const string BrowserHost = "AdVideoSearch.BrowserHost";

    private static Assembly Load(string name) => Assembly.Load(name);

    private static IReadOnlyList<string> References(string assembly) =>
        Load(assembly).GetReferencedAssemblies().Select(reference => reference.Name ?? string.Empty).ToList();

    [Fact]
    public void DomainDependsOnNothingElseInTheSolution()
    {
        var forbidden = References(Domain).Where(name => name.StartsWith("AdVideoSearch", StringComparison.Ordinal)).ToList();

        Assert.True(forbidden.Count == 0, $"{Domain} must not reference {string.Join(", ", forbidden)}");
    }

    [Fact]
    public void ApplicationDependsOnDomainOnly()
    {
        var forbidden = References(Application)
            .Where(name => name.StartsWith("AdVideoSearch", StringComparison.Ordinal))
            .Where(name => name != Domain)
            .ToList();

        Assert.True(forbidden.Count == 0, $"{Application} must not reference {string.Join(", ", forbidden)}");
    }

    [Fact]
    public void InfrastructureDependsOnDomainAndApplicationNeverOnHosts()
    {
        var forbidden = References(Infrastructure).Where(name => name is Api or BrowserHost).ToList();

        Assert.True(forbidden.Count == 0, $"{Infrastructure} must not reference {string.Join(", ", forbidden)}");
    }

    [Fact]
    public void TheTwoHostsDoNotReferenceEachOther()
    {
        Assert.DoesNotContain(BrowserHost, References(Api));
        Assert.DoesNotContain(Api, References(BrowserHost));
    }

    [Fact]
    public void NoProductionAssemblyReferencesATestProject()
    {
        var production = new[]
        {
            Domain, Application, Infrastructure, Api, BrowserHost,
            "AdVideoSearch.Infrastructure.Migrations.SqlServer",
            "AdVideoSearch.Infrastructure.Migrations.Postgres",
        };

        foreach (var assembly in production)
        {
            var tests = References(assembly).Where(name => name.Contains("Tests", StringComparison.Ordinal)).ToList();
            Assert.True(tests.Count == 0, $"{assembly} must not reference {string.Join(", ", tests)}");
        }
    }

    [Fact]
    public void NamespacesMatchTheFoldersTheyLiveIn()
    {
        var root = RepositoryRoot();
        var offenders = new List<string>();

        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            var declared = DeclaredNamespace(file);
            if (declared is null)
            {
                continue;
            }

            var relative = Path.GetRelativePath(Path.Combine(root, "src"), file);
            var segments = relative.Split(Path.DirectorySeparatorChar).ToList();
            var expected = string.Join('.', segments.Take(segments.Count - 1));

            if (!declared.Equals(expected, StringComparison.Ordinal))
            {
                offenders.Add($"{relative} declares {declared}, expected {expected}");
            }
        }

        Assert.True(offenders.Count == 0, string.Join(Environment.NewLine, offenders));
    }

    private static string? DeclaredNamespace(string file)
    {
        foreach (var line in File.ReadLines(file))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("namespace ", StringComparison.Ordinal) && trimmed.EndsWith(';'))
            {
                return trimmed["namespace ".Length..].TrimEnd(';').Trim();
            }
        }

        return null;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AdVideoSearch.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("AdVideoSearch.slnx not found above the test output.");
    }
}

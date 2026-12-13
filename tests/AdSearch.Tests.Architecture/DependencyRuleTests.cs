using AdSearch.Tests.Architecture.TestSupport;
using Mono.Cecil;

namespace AdSearch.Tests.Architecture;

/// <summary>Design section 3.2, enforced on what the projects declare and on what the compiler emitted.</summary>
public sealed class DependencyRuleTests
{
    [Fact]
    public void Every_project_in_the_solution_is_named_by_the_design()
    {
        var unnamed = ProjectGraph
            .Load()
            .Where(node => !DesignDependencyRules.AllowedReferences.ContainsKey(node.Name))
            .Select(node => node.Name)
            .ToArray();

        Assert.True(
            unnamed.Length == 0,
            "Projects the design does not name: " + string.Join(", ", unnamed));
    }

    [Fact]
    public void Production_projects_reference_only_what_the_design_allows()
    {
        var violations = new List<string>();

        foreach (var project in ProjectGraph.Load())
        {
            if (!DesignDependencyRules.AllowedReferences.TryGetValue(project.Name, out var allowed))
            {
                violations.Add($"{project.Name}: not a project the design names");
                continue;
            }

            violations.AddRange(
                project.ProjectReferences
                    .Where(reference => !allowed.Contains(reference, StringComparer.Ordinal))
                    .Select(reference => $"{project.Name} -> {reference}"));
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void Production_assemblies_reference_only_what_the_design_allows()
    {
        var violations = new List<string>();

        foreach (var file in ProductionAssemblies.Files())
        {
            using var assembly = AssemblyDefinition.ReadAssembly(file);
            var name = assembly.Name.Name;

            foreach (var reference in assembly.MainModule.AssemblyReferences)
            {
                if (reference.Name.StartsWith("AdSearch.", StringComparison.Ordinal)
                    && !DesignDependencyRules.Allows(name, reference.Name))
                {
                    violations.Add($"{name} -> {reference.Name}");
                }
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void Source_projects_reference_no_relay_no_ef_core_and_no_cache()
    {
        var violations = new List<string>();

        foreach (var project in ProjectGraph.Load().Where(node => node.Name.StartsWith("AdSearch.Sources.", StringComparison.Ordinal)))
        {
            violations.AddRange(
                project.PackageReferences
                    .Where(package => DesignDependencyRules.ForbiddenSourcePackages.Contains(package, StringComparer.Ordinal))
                    .Select(package => $"{project.Name} -> {package}"));
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void Production_projects_never_reference_a_test_project()
    {
        var violations = ProjectGraph
            .Load()
            .SelectMany(project => project.ProjectReferences
                .Where(reference => reference.StartsWith("AdSearch.Tests", StringComparison.Ordinal))
                .Select(reference => $"{project.Name} -> {reference}"))
            .ToArray();

        Assert.True(violations.Length == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void The_rules_cover_every_project_that_ships()
    {
        var shipped = ProductionAssemblies
            .Files()
            .Select(file => System.IO.Path.GetFileNameWithoutExtension(file))
            .ToArray();

        var uncovered = shipped
            .Where(name => !DesignDependencyRules.AllowedReferences.ContainsKey(name))
            .ToArray();

        Assert.True(uncovered.Length == 0, "Shipped assemblies with no rule: " + string.Join(", ", uncovered));
    }
}

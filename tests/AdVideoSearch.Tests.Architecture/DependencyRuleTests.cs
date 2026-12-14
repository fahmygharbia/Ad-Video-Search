using AdVideoSearch.Tests.Architecture.TestSupport;
using Mono.Cecil;

namespace AdVideoSearch.Tests.Architecture;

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
                if (reference.Name.StartsWith("AdVideoSearch.", StringComparison.Ordinal)
                    && !DesignDependencyRules.Allows(name, reference.Name))
                {
                    violations.Add($"{name} -> {reference.Name}");
                }
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    /// <summary>
    /// The adapters read a platform and return cards; they never store anything and never reach a
    /// cache. The layer is one assembly now, so the rule is the namespace rather than the project.
    /// </summary>
    [Fact]
    public void Source_adapters_reference_no_persistence_and_no_cache()
    {
        var infrastructure = ProductionAssemblies
            .Files()
            .Single(file => string.Equals(
                Path.GetFileNameWithoutExtension(file),
                "AdVideoSearch.Infrastructure",
                StringComparison.Ordinal));

        using var assembly = AssemblyDefinition.ReadAssembly(infrastructure);
        var violations = new List<string>();

        foreach (var type in assembly.MainModule.Types.SelectMany(Flatten))
        {
            if (!type.FullName.StartsWith("AdVideoSearch.Infrastructure.Sources.", StringComparison.Ordinal))
            {
                continue;
            }

            violations.AddRange(
                ReferencedAssemblies(type)
                    .Where(name => DesignDependencyRules.ForbiddenSourcePackages
                        .Any(package => name.StartsWith(package, StringComparison.Ordinal)))
                    .Select(name => $"{type.FullName} -> {name}"));
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void Production_projects_never_reference_a_test_project()
    {
        var violations = ProjectGraph
            .Load()
            .SelectMany(project => project.ProjectReferences
                .Where(reference => reference.StartsWith("AdVideoSearch.Tests", StringComparison.Ordinal))
                .Select(reference => $"{project.Name} -> {reference}"))
            .ToArray();

        Assert.True(violations.Length == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void The_rules_cover_every_project_that_ships()
    {
        var shipped = ProductionAssemblies
            .Files()
            .Select(file => Path.GetFileNameWithoutExtension(file))
            .ToArray();

        var uncovered = shipped
            .Where(name => !DesignDependencyRules.AllowedReferences.ContainsKey(name))
            .ToArray();

        Assert.True(uncovered.Length == 0, "Shipped assemblies with no rule: " + string.Join(", ", uncovered));
    }

    private static IEnumerable<TypeDefinition> Flatten(TypeDefinition type) =>
        type.NestedTypes.SelectMany(Flatten).Prepend(type);

    /// <summary>Every assembly a type names, in its signature or in its body.</summary>
    private static IEnumerable<string> ReferencedAssemblies(TypeDefinition type)
    {
        var scopes = new List<string>();

        void Take(TypeReference? reference)
        {
            if (reference?.Scope is AssemblyNameReference scope)
            {
                scopes.Add(scope.Name);
            }
        }

        Take(type.BaseType);

        foreach (var implementation in type.Interfaces)
        {
            Take(implementation.InterfaceType);
        }

        foreach (var field in type.Fields)
        {
            Take(field.FieldType);
        }

        foreach (var method in type.Methods)
        {
            Take(method.ReturnType);

            foreach (var parameter in method.Parameters)
            {
                Take(parameter.ParameterType);
            }

            if (!method.HasBody)
            {
                continue;
            }

            foreach (var instruction in method.Body.Instructions)
            {
                switch (instruction.Operand)
                {
                    case TypeReference typeReference:
                        Take(typeReference);
                        break;
                    case MethodReference methodReference:
                        Take(methodReference.DeclaringType);
                        break;
                    case FieldReference fieldReference:
                        Take(fieldReference.DeclaringType);
                        break;
                }
            }
        }

        return scopes.Distinct(StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal);
    }
}

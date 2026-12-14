using AdVideoSearch.Tests.Architecture.TestSupport;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace AdVideoSearch.Tests.Architecture;

/// <summary>
/// The other half of the relay's deletion contract: a job's state may only change through
/// <c>DownloadJobStore</c>, which asks <c>JobStateMachine</c>. That is what makes the M1 race
/// (sweeper and transfer both writing the state) impossible to reintroduce by accident.
/// </summary>
public sealed class StateTransitionRuleTests
{
    private const string InfrastructureAssembly = "AdVideoSearch.Infrastructure";
    private const string StoreType = "AdVideoSearch.Infrastructure.Relay.DownloadJobStore";
    private const string Mutator = "TryApplyState";

    [Fact]
    public void Only_the_job_store_may_apply_a_state_change()
    {
        var infrastructure = ProductionAssemblies
            .Files()
            .Single(file => string.Equals(
                Path.GetFileNameWithoutExtension(file),
                InfrastructureAssembly,
                StringComparison.Ordinal));

        using var assembly = AssemblyDefinition.ReadAssembly(infrastructure);

        var found = assembly.MainModule.Types
            .SelectMany(Flatten)
            .SelectMany(type => type.Methods.SelectMany(method => Calls(method)
                .Where(call => string.Equals(call.Name, Mutator, StringComparison.Ordinal))
                .Select(call => $"{type.FullName}.{method.Name}")))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Assert.True(found.Length > 0, $"no call to {Mutator} found in {infrastructure}");

        var callers = found;
        Assert.All(callers, caller => Assert.StartsWith(StoreType + ".", caller, StringComparison.Ordinal));
    }

    private static IEnumerable<MethodReference> Calls(MethodDefinition method)
    {
        if (!method.HasBody)
        {
            yield break;
        }

        foreach (var instruction in method.Body.Instructions)
        {
            if (instruction.OpCode is { } opcode
                && (opcode == OpCodes.Call || opcode == OpCodes.Callvirt)
                && instruction.Operand is MethodReference reference)
            {
                yield return reference;
            }
        }
    }

    private static IEnumerable<TypeDefinition> Flatten(TypeDefinition type) =>
        type.NestedTypes.SelectMany(Flatten).Prepend(type);
}

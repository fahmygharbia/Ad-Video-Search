using Mono.Cecil;
using Mono.Cecil.Cil;

namespace AdVideoSearch.Tests.Architecture.TestSupport;

/// <summary>
/// Finds code that touches the file system by reading the compiled IL, so the rule holds for the
/// binary that ships rather than for a naming convention.
/// </summary>
internal static class FileSystemUsageScanner
{
    private static readonly HashSet<string> FileSystemTypes = new(StringComparer.Ordinal)
    {
        "System.IO.File",
        "System.IO.FileStream",
        "System.IO.FileInfo",
        "System.IO.Directory",
        "System.IO.DirectoryInfo",
        "System.IO.DriveInfo",
        "System.IO.FileSystemWatcher",
    };

    /// <summary>Returns "Type.Method" for every method that reaches a file-system type.</summary>
    internal static IReadOnlyList<string> FindViolations(string assemblyPath)
    {
        using var assembly = AssemblyDefinition.ReadAssembly(assemblyPath);

        var violations = new List<string>();

        foreach (var type in assembly.MainModule.Types.SelectMany(Flatten))
        {
            foreach (var method in type.Methods)
            {
                if (method.HasBody && method.Body.Instructions.Any(ReachesFileSystem))
                {
                    violations.Add($"{type.FullName}.{method.Name}");
                }
            }
        }

        return violations
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
    }

    private static bool ReachesFileSystem(Instruction instruction) =>
        instruction.OpCode == OpCodes.Call
        && instruction.Operand is MemberReference member
        && member.DeclaringType is not null
        && FileSystemTypes.Contains(member.DeclaringType.FullName);

    private static IEnumerable<TypeDefinition> Flatten(TypeDefinition type) =>
        type.NestedTypes.SelectMany(Flatten).Prepend(type);
}

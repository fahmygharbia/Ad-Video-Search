using System.Xml.Linq;

namespace AdVideoSearch.Tests.Architecture.TestSupport;

internal sealed record ProjectNode(string Name, IReadOnlyList<string> ProjectReferences, IReadOnlyList<string> PackageReferences);

/// <summary>Reads the project files under src/ so the rules are checked against what is declared.</summary>
internal static class ProjectGraph
{
    internal static IReadOnlyList<ProjectNode> Load() =>
        Directory
            .EnumerateFiles(System.IO.Path.Combine(RepositoryRoot.Path, "src"), "*.csproj", SearchOption.AllDirectories)
            .Select(Read)
            .OrderBy(node => node.Name, StringComparer.Ordinal)
            .ToArray();

    private static ProjectNode Read(string path)
    {
        var document = XDocument.Load(path);

        return new ProjectNode(
            System.IO.Path.GetFileNameWithoutExtension(path),
            Items(document, "ProjectReference").Select(ProjectName).ToArray(),
            Items(document, "PackageReference").ToArray());
    }

    private static IEnumerable<string> Items(XDocument document, string itemName) =>
        document
            .Descendants()
            .Where(element => element.Name.LocalName == itemName)
            .Select(element => (string?)element.Attribute("Include"))
            .Where(value => !string.IsNullOrEmpty(value))
            .Select(value => value!);

    private static string ProjectName(string include) =>
        System.IO.Path.GetFileNameWithoutExtension(include.Replace('\\', '/'));
}

namespace AdVideoSearch.Tests.Architecture.TestSupport;

/// <summary>The solution directory, found by walking up from the test binaries.</summary>
internal static class RepositoryRoot
{
    private static readonly string[] SolutionFiles = ["AdVideoSearch.slnx", "AdVideoSearch.sln"];

    internal static string Path { get; } = Find();

    private static string Find()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (SolutionFiles.Any(file => File.Exists(System.IO.Path.Combine(directory.FullName, file))))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException(
            $"No solution file above {AppContext.BaseDirectory}.");
    }
}

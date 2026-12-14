namespace AdVideoSearch.Tests.Architecture.TestSupport;

/// <summary>
/// Deliberately breaks the file-system rule so the architecture test can prove it detects a
/// violation instead of passing because there was nothing to find.
/// </summary>
internal static class FileSystemViolationFixture
{
    internal static string Read() => File.ReadAllText("not-a-real-file.txt");
}

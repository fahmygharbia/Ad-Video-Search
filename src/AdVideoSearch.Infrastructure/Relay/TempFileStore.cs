namespace AdVideoSearch.Infrastructure.Relay;

/// <summary>
/// The only component that touches the file system (design 3.2, 8.2). Every temporary file is
/// <c>{tempRoot}/{jobId}/{token}.part</c>, and the architecture test proves no other assembly can
/// reach <c>System.IO.File</c>.
/// </summary>
public sealed class TempFileStore
{
    public TempFileStore(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        Root = Path.GetFullPath(root);
    }

    public string Root { get; }

    /// <summary>The path for one job's partial file, with its directory created.</summary>
    public string CreatePath(Guid jobId, string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);

        var directory = Path.Combine(Root, jobId.ToString("D"));
        Directory.CreateDirectory(directory);

        return Path.Combine(directory, token + ".part");
    }

    public bool Exists(string path) => File.Exists(path);

    public long Length(string path) => File.Exists(path) ? new FileInfo(path).Length : 0;

    public DateTimeOffset CreatedAt(string path) => new(File.GetCreationTimeUtc(path), TimeSpan.Zero);

    /// <summary>Opens the partial file for appending, creating it when it is missing.</summary>
    public FileStream OpenAppend(string path) =>
        new(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite, bufferSize: 64 * 1024, useAsync: true);

    /// <summary>Opens the partial file for reading, for the client's own download.</summary>
    public Stream OpenRead(string path) =>
        new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, bufferSize: 64 * 1024, useAsync: true);

    public void Truncate(string path)
    {
        using var stream = new FileStream(path, FileMode.Truncate, FileAccess.Write, FileShare.ReadWrite);
    }

    public void Delete(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    /// <summary>Every partial file under the root, with its directory.</summary>
    public IReadOnlyList<string> Enumerate()
    {
        if (!Directory.Exists(Root))
        {
            return [];
        }

        return Directory.EnumerateFiles(Root, "*.part", SearchOption.AllDirectories).ToArray();
    }

    /// <summary>
    /// Removes the directory that holds one job's file, when it is empty. It is the job's own
    /// directory, so this cannot disturb a job that is being created next to it.
    /// </summary>
    public void RemoveDirectory(string path)
    {
        var directory = Path.GetDirectoryName(path);

        if (directory is null || !Directory.Exists(directory))
        {
            return;
        }

        if (!Directory.EnumerateFileSystemEntries(directory).Any())
        {
            Directory.Delete(directory);
        }
    }

    public void RemoveEmptyDirectories()
    {
        if (!Directory.Exists(Root))
        {
            return;
        }

        foreach (var directory in Directory.EnumerateDirectories(Root))
        {
            if (!Directory.EnumerateFileSystemEntries(directory).Any())
            {
                Directory.Delete(directory);
            }
        }
    }

    public void EnsureRoot()
    {
        Directory.CreateDirectory(Root);
    }
}

using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain.Sources;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using AdVideoSearch.Domain;
using AdVideoSearch.Infrastructure.Relay;

namespace AdVideoSearch.Tests.Relay.Support;

/// <summary>Building batches and reading archives back, so the batch tests stay about behaviour.</summary>
internal static class BatchSupport
{
    /// <summary>One item whose position is its index, named so a mis-ordered archive is obvious.</summary>
    public static BatchItemSpec Spec(int index, SourceId source = SourceId.Meta) => new(
        new AdRef(source, source is SourceId.Google ? SourceSurface.TransparencyCenter : SourceSurface.AdLibrary, $"{source}:{index}"),
        $"Advertiser {index}",
        (1000 + index).ToString(CultureInfo.InvariantCulture),
        $"Advertiser {index}",
        new DateOnly(2026, 11, index));

    public static BatchItemSpec[] Specs(int count) =>
        Enumerable.Range(1, count).Select(index => Spec(index)).ToArray();

    /// <summary>The entries of a recorded archive, in the order the central directory kept them.</summary>
    public static IReadOnlyList<(string Name, byte[] Bytes)> Entries(byte[] archive)
    {
        using var zip = new ZipArchive(new MemoryStream(archive), ZipArchiveMode.Read);

        return zip.Entries
            .Select(entry =>
            {
                using var stream = entry.Open();
                using var copy = new MemoryStream();
                stream.CopyTo(copy);

                return (entry.FullName, copy.ToArray());
            })
            .ToArray();
    }

    public static string Text(byte[] archive, string name)
    {
        var entry = Entries(archive).Single(item => string.Equals(item.Name, name, StringComparison.Ordinal));

        return Encoding.UTF8.GetString(entry.Bytes);
    }
}

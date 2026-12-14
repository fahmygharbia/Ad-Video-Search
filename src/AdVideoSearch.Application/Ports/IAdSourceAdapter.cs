using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain.Sources;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Application.Ports;

/// <summary>
/// The adapter contract (design 4.1). An adapter fetches and parses; it never stores, queues,
/// caches or touches the file system. <see cref="SearchAsync"/> yields <see cref="AdPage"/>
/// rather than a card so the stream stays progressive and the source's own count survives.
/// </summary>
public interface IAdSourceAdapter
{
    SourceId Source { get; }

    SourceSurface Surface { get; }

    SourceCapabilities Capabilities { get; }

    IAsyncEnumerable<AdPage> SearchAsync(AdQuery query, CancellationToken ct);

    Task<AdDetail> GetDetailAsync(AdRef adRef, CancellationToken ct);

    Task<MediaDescriptor> ResolveMediaAsync(AdRef adRef, CancellationToken ct);
}

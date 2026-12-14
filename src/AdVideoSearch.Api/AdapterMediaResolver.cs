using AdVideoSearch.Application.Search;
using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain;
using AdVideoSearch.Infrastructure.Relay;
using AdVideoSearch.Application.Ports;

namespace AdVideoSearch.Api;

/// <summary>
/// The composition point between the adapter contract and the relay (design 8.1): the relay asks
/// this for the media of one ad at job start, and this asks the source's adapter. The relay never
/// sees an adapter, and no adapter ever sees the relay.
/// </summary>
public sealed class AdapterMediaResolver : IMediaResolver
{
    private readonly SourceRegistry _registry;

    public AdapterMediaResolver(SourceRegistry registry) =>
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));

    public async Task<ResolvedMedia> ResolveAsync(AdRef adRef, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(adRef);

        IAdSourceAdapter adapter;

        try
        {
            adapter = _registry.All.Single(candidate =>
                candidate.Source == adRef.Source && candidate.Surface == adRef.Surface);
        }
        catch (InvalidOperationException)
        {
            throw new MediaNotAvailableException($"{adRef.Source} is not connected.");
        }

        MediaDescriptor descriptor;

        try
        {
            descriptor = await adapter.ResolveMediaAsync(adRef, ct).ConfigureAwait(false);
        }
        catch (AdapterFaultException fault) when (fault.Fault is AdapterFault.NotSupported)
        {
            // A preview-only source is a labelled gap, not a failure (design 4.4).
            throw new MediaNotAvailableException(fault.Message);
        }

        return new ResolvedMedia(descriptor.Url, descriptor.ContentType, descriptor.SupportsRange, descriptor.ExpiresAt);
    }
}

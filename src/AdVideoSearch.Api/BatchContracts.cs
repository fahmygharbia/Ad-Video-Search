using AdVideoSearch.Domain.Jobs;
using AdVideoSearch.Domain.Sources;
using AdVideoSearch.Domain;
using AdVideoSearch.Infrastructure.Relay;

namespace AdVideoSearch.Api;

/// <summary>One ad in a batch request, in the order the user selected it.</summary>
public sealed record BatchItemRequestDto(
    SourceId Source,
    SourceSurface? Surface,
    string InternalKey,
    string? Label,
    string? AdId,
    string? Advertiser,
    DateOnly? FirstShown);

/// <summary>A request to download a selection as one archive.</summary>
public sealed record BatchRequestDto(string? Name, IReadOnlyList<BatchItemRequestDto>? Items);

/// <summary>One queue row: the item's place, what it is, and where the transfer has got to.</summary>
public sealed record BatchItemDto(
    int Position,
    string Source,
    string InternalKey,
    string Label,
    string State,
    long BytesWritten,
    long? BytesExpected,
    string? Fault,
    string? Filename,
    bool RestartedFromZero);

/// <summary>The batch as the queue panel and the archive link read it.</summary>
public sealed record BatchDto(
    Guid BatchId,
    string Name,
    string State,
    int Attempt,
    DateTimeOffset CreatedAt,
    int MaxItems,
    IReadOnlyList<BatchItemDto> Items,
    string ZipUrl)
{
    public static BatchDto From(BatchDownload batch, int maxItems) => new(
        batch.Id,
        batch.Name,
        batch.State.ToString(),
        batch.Attempt,
        batch.CreatedAt,
        maxItems,
        batch.Items.Select(ToDto).ToArray(),
        $"/api/batches/{batch.Id:D}/zip");

    private static BatchItemDto ToDto(BatchItem item)
    {
        // The row's state is the job's state, except where the source refused the ad outright: there
        // is no job then, and "no file" is a different sentence from "failed".
        var state = item.IsDelivered
            ? JobState.Done.ToString()
            : item.Refusal is not null
                ? "Refused"
                : item.Failure is not null
                    ? JobState.Failed.ToString()
                    : item.Job?.State.ToString() ?? JobState.Queued.ToString();

        return new BatchItemDto(
            item.Position,
            item.AdRef.Source.ToString(),
            item.AdRef.InternalKey,
            item.Label,
            state,
            item.Bytes,
            item.BytesExpected,
            item.Refusal ?? item.Failure ?? item.Job?.LastFault,
            item.EntryName,
            item.RestartedFromZero);
    }
}

using System.Globalization;

namespace AdVideoSearch.Infrastructure.Relay;

/// <summary>Why a temporary file was deleted. Every deletion names one (design 8.4).</summary>
public enum DeletionReason
{
    /// <summary>The download finished and the file was not needed any more.</summary>
    Completed = 1,

    /// <summary>The user cancelled the job.</summary>
    Cancelled = 2,

    /// <summary>The client stopped reading for longer than the abandonment window.</summary>
    Abandoned = 3,

    /// <summary>The file reached the maximum age, even if it was mid-stream.</summary>
    Expired = 4,

    /// <summary>A startup sweep found a file with no live job, or one past the ceiling.</summary>
    Recovered = 5,

    /// <summary>The transfer failed and the partial file was removed.</summary>
    Failed = 6,
}

/// <summary>One audit line: job id, byte count and reason (design 8.4, criterion 9).</summary>
public sealed record DeletionRecord(Guid JobId, long Bytes, DeletionReason Reason, DateTimeOffset At)
{
    public override string ToString() =>
        string.Format(
            CultureInfo.InvariantCulture,
            "job={0} bytes={1} reason={2} at={3:O}",
            JobId,
            Bytes,
            Reason,
            At);
}

/// <summary>The audit trail every deletion writes to.</summary>
public interface IDeletionAudit
{
    void Record(DeletionRecord record);

    IReadOnlyList<DeletionRecord> Records { get; }
}

/// <summary>
/// The in-process audit sink M1 ships. It is append-only and thread-safe, and it is the object the
/// deletion tests read, which is what makes "we delete" a fact rather than an intention.
/// </summary>
public sealed class DeletionAudit : IDeletionAudit
{
    private readonly List<DeletionRecord> _records = [];
    private readonly Lock _gate = new();

    public IReadOnlyList<DeletionRecord> Records
    {
        get
        {
            lock (_gate)
            {
                return _records.ToArray();
            }
        }
    }

    public void Record(DeletionRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        lock (_gate)
        {
            _records.Add(record);
        }
    }
}

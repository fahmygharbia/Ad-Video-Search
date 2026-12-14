using AdVideoSearch.Domain.Accounts;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Application.Accounts;

/// <summary>
/// The in-flight slots a user holds: one search, two downloads (design 7.3, PRD 10.2). This is the
/// rule that stops one user's burst from consuming a source's whole allowance, so it lives in
/// memory next to the requests that hold it and is released by the same code path that acquired it.
/// </summary>
/// <remarks>
/// v1 runs one API instance, which is what the design's host plan describes. With two instances
/// this would need a shared store, and that is recorded in the README rather than pretended here.
/// </remarks>
public sealed class ConcurrencyLimiter
{
    private readonly Dictionary<(Guid User, UsageKind Kind), int> _held = [];
    private readonly Lock _gate = new();

    /// <summary>Takes one slot, or reports that the cap is already reached.</summary>
    public bool TryAcquire(Guid userId, UsageKind kind, int cap)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(cap, 1);

        lock (_gate)
        {
            var held = _held.GetValueOrDefault((userId, kind));

            if (held >= cap)
            {
                return false;
            }

            _held[(userId, kind)] = held + 1;

            return true;
        }
    }

    /// <summary>Gives one slot back. A release with nothing held is a no-op, never a negative count.</summary>
    public void Release(Guid userId, UsageKind kind)
    {
        lock (_gate)
        {
            var key = (userId, kind);
            var held = _held.GetValueOrDefault(key);

            if (held <= 1)
            {
                _held.Remove(key);
            }
            else
            {
                _held[key] = held - 1;
            }
        }
    }

    /// <summary>How many slots this user holds right now, which is what the tests assert.</summary>
    public int Held(Guid userId, UsageKind kind)
    {
        lock (_gate)
        {
            return _held.GetValueOrDefault((userId, kind));
        }
    }
}

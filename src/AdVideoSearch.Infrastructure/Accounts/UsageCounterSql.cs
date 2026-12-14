namespace AdVideoSearch.Infrastructure.Accounts;

/// <summary>
/// The only place the account surface writes SQL an engine has to understand on its own terms.
/// </summary>
/// <remarks>
/// These statements are the quota gate, and their whole value is that each one is atomic: it decides
/// and records in a single statement, so two requests arriving together cannot both read nineteen and
/// both write twenty. That cannot be expressed in provider-neutral LINQ, so it is written once per
/// engine here, and every other query in this layer is LINQ and therefore identical on both.
/// The two versions are not loose translations of each other: both insert when the row is absent,
/// both increment only while the cap allows, and both report one affected row when they accepted and
/// none when they refused.
/// </remarks>
internal static class UsageCounterSql
{
    internal static FormattableString ConsumeSearch(
        AccountsProvider provider,
        Guid userId,
        string window,
        DateTimeOffset start,
        int cap)
    {
        if (provider == AccountsProvider.Postgres)
        {
            return $"""
                    INSERT INTO usage_counters (user_id, "window", window_start, searches, downloads)
                    VALUES ({userId}, {window}, {start}, 1, 0)
                    ON CONFLICT (user_id, "window", window_start)
                    DO UPDATE SET searches = usage_counters.searches + 1
                    WHERE usage_counters.searches < {cap}
                    """;
        }

        return $"""
                MERGE usage_counters WITH (HOLDLOCK) AS target
                USING (SELECT {userId} AS user_id, {window} AS [window], {start} AS window_start) AS source
                ON target.user_id = source.user_id
                   AND target.[window] = source.[window]
                   AND target.window_start = source.window_start
                WHEN MATCHED AND target.searches < {cap}
                    THEN UPDATE SET searches = target.searches + 1
                WHEN NOT MATCHED
                    THEN INSERT (user_id, [window], window_start, searches, downloads)
                         VALUES ({userId}, {window}, {start}, 1, 0);
                """;
    }

    internal static FormattableString ConsumeDownloads(
        AccountsProvider provider,
        Guid userId,
        string window,
        DateTimeOffset start,
        int count,
        int cap)
    {
        if (provider == AccountsProvider.Postgres)
        {
            return $"""
                    INSERT INTO usage_counters (user_id, "window", window_start, searches, downloads)
                    VALUES ({userId}, {window}, {start}, 0, {count})
                    ON CONFLICT (user_id, "window", window_start)
                    DO UPDATE SET downloads = usage_counters.downloads + {count}
                    WHERE usage_counters.downloads + {count} <= {cap}
                    """;
        }

        return $"""
                MERGE usage_counters WITH (HOLDLOCK) AS target
                USING (SELECT {userId} AS user_id, {window} AS [window], {start} AS window_start) AS source
                ON target.user_id = source.user_id
                   AND target.[window] = source.[window]
                   AND target.window_start = source.window_start
                WHEN MATCHED AND target.downloads + {count} <= {cap}
                    THEN UPDATE SET downloads = target.downloads + {count}
                WHEN NOT MATCHED
                    THEN INSERT (user_id, [window], window_start, searches, downloads)
                         VALUES ({userId}, {window}, {start}, 0, {count});
                """;
    }

    internal static FormattableString RefundDownloads(
        AccountsProvider provider,
        Guid userId,
        string window,
        DateTimeOffset start,
        int count)
    {
        if (provider == AccountsProvider.Postgres)
        {
            return $"""
                    UPDATE usage_counters
                    SET downloads = CASE WHEN downloads < {count} THEN 0 ELSE downloads - {count} END
                    WHERE user_id = {userId} AND "window" = {window} AND window_start = {start}
                    """;
        }

        return $"""
                UPDATE usage_counters
                SET downloads = CASE WHEN downloads < {count} THEN 0 ELSE downloads - {count} END
                WHERE user_id = {userId} AND [window] = {window} AND window_start = {start}
                """;
    }
}

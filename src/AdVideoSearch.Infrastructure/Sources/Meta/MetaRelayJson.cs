namespace AdVideoSearch.Infrastructure.Sources.Meta;

/// <summary>
/// The brace matcher the design asks for (design 5.1, step 6): find a key in the document, then
/// take the object that follows it, honouring strings and escapes so a brace inside a caption does
/// not end the object early. Pure: a string in, a string out, no clock and no disk.
/// </summary>
public static class MetaRelayJson
{
    /// <summary>Finds <c>"key": { ... }</c> in <paramref name="document"/> and returns the object's text.</summary>
    public static bool TryExtract(string document, string key, out string json)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        json = string.Empty;

        var needle = "\"" + key + "\":";
        var searchFrom = 0;

        while (searchFrom < document.Length)
        {
            var at = document.IndexOf(needle, searchFrom, StringComparison.Ordinal);

            if (at < 0)
            {
                return false;
            }

            var start = at + needle.Length;

            while (start < document.Length && char.IsWhiteSpace(document[start]))
            {
                start++;
            }

            if (start < document.Length && document[start] == '{')
            {
                var end = MatchObject(document, start);

                if (end > start)
                {
                    json = document[start..(end + 1)];

                    return true;
                }

                return false;
            }

            searchFrom = at + needle.Length;
        }

        return false;
    }

    /// <summary>The index of the brace that closes the object opening at <paramref name="start"/>, or -1.</summary>
    public static int MatchObject(string document, int start)
    {
        ArgumentNullException.ThrowIfNull(document);

        var depth = 0;
        var inString = false;
        var escaped = false;

        for (var index = start; index < document.Length; index++)
        {
            var current = document[index];

            if (inString)
            {
                if (escaped)
                {
                    escaped = false;
                }
                else if (current == '\\')
                {
                    escaped = true;
                }
                else if (current == '"')
                {
                    inString = false;
                }

                continue;
            }

            switch (current)
            {
                case '"':
                    inString = true;
                    break;
                case '{':
                    depth++;
                    break;
                case '}':
                    depth--;

                    if (depth == 0)
                    {
                        return index;
                    }

                    break;
                default:
                    break;
            }
        }

        return -1;
    }
}

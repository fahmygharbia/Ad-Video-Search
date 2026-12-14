using System.Diagnostics;
using System.Globalization;

namespace AdVideoSearch.Infrastructure.Browser;

/// <summary>
/// Leaves nothing running (design 5.2). Playwright closes the browser it launched, but a closed
/// driver can still leave Chrome's helper processes behind: a zygote, a GPU process, renderers and
/// a crashpad handler each have their own command line. Every Chrome process for one host carries
/// that host's profile directory in its command line, so the profile is the handle the guard uses
/// to find and kill the whole tree, not just the parent.
/// </summary>
/// <remarks>
/// This is Linux-only, which is where the design deploys (design 12). It reads no files: it asks
/// <c>pgrep</c> and <c>kill</c>, because the only code allowed to touch the file system is the relay
/// (design 3.2), and it removes the profile directory with <c>rm -rf</c> for the same reason.
/// </remarks>
public static class ChromeProcessGuard
{
    /// <summary>How many processes carry this profile token right now.</summary>
    public static int Count(string profileToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profileToken);

        return Pids(profileToken).Count;
    }

    /// <summary>
    /// Kills every process carrying the profile token: SIGTERM, a grace period, then SIGKILL for
    /// whatever is left. Returns how many processes were still alive after the grace period.
    /// </summary>
    public static int Kill(string profileToken, TimeSpan grace)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profileToken);

        if (!OperatingSystem.IsLinux())
        {
            return 0;
        }

        foreach (var pid in Pids(profileToken))
        {
            Signal("TERM", pid);
        }

        var deadline = DateTime.UtcNow + grace;

        while (DateTime.UtcNow < deadline && Pids(profileToken).Count > 0)
        {
            Thread.Sleep(50);
        }

        var survivors = Pids(profileToken);

        foreach (var pid in survivors)
        {
            Signal("KILL", pid);
        }

        return survivors.Count;
    }

    /// <summary>Removes a profile directory the guard's processes were using.</summary>
    public static void RemoveProfile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        Run("rm", ["-rf", "--", path]);
    }

    private static List<int> Pids(string profileToken)
    {
        if (!OperatingSystem.IsLinux())
        {
            return [];
        }

        var output = Run("pgrep", ["-f", "--", profileToken]);

        return output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => int.TryParse(line, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid) ? pid : 0)
            .Where(pid => pid > 0)
            .ToList();
    }

    private static void Signal(string signal, int pid) =>
        Run("kill", ["-" + signal, pid.ToString(CultureInfo.InvariantCulture)]);

    private static string Run(string file, IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo(file)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(start);

            if (process is null)
            {
                return string.Empty;
            }

            var output = process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            process.WaitForExit(5_000);

            return output;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // No pgrep, no kill: nothing to guard with, and the caller still gets an honest zero.
            return string.Empty;
        }
    }
}

using AdVideoSearch.Api.Accounts;

namespace AdVideoSearch.Api.Secrets;

/// <summary>
/// Reports which settings a run needs and whether each one has a value: name and state, nothing else.
/// A value is never read into a message, printed or returned; a setting counts as set when
/// configuration answers with something that is not blank, and that is the whole of the report.
/// </summary>
public static class SecretsCheck
{
    /// <summary>The switch that asks for the report instead of starting the product.</summary>
    public const string Switch = "--check-secrets";

    /// <summary>
    /// Every setting a run is given, in the order the report lists them. The ones a run cannot start
    /// without are the two the product already refuses to start without, plus the address a
    /// confirmation link points at.
    /// </summary>
    internal static readonly Setting[] Settings =
    [
        new(
            $"ConnectionStrings:{AccountsConfiguration.ConnectionStringName}",
            Required: true,
            "the database the accounts live in"),
        new(
            "Accounts:IpHashPepper",
            Required: true,
            "the key behind the address hash, at least 16 characters"),
        new(
            "Accounts:PublicBaseUrl",
            Required: true,
            "where a confirmation link points, absolute and ending in a slash"),
        new(
            "Accounts:AdministratorEmails:0",
            Required: false,
            "the first administrator, if the admin surface is wanted"),
        new(
            "Sources:TikTok:Salt",
            Required: false,
            "the salt the TikTok bundle is signed with, when that bundle is read"),
    ];

    /// <summary>
    /// Writes the report and answers with the exit code: 0 when every required setting is set, 1 when
    /// one is missing, so the same check works by hand and in a pipeline.
    /// </summary>
    public static int Run(IConfiguration configuration, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(output);

        var missing = 0;

        output.WriteLine("Settings for a run. Whether each one is set, never what it is.");

        foreach (var setting in Settings)
        {
            var isSet = !string.IsNullOrWhiteSpace(configuration[setting.Name]);

            if (!isSet && setting.Required)
            {
                missing++;
            }

            output.WriteLine(
                $"{setting.Name,-38} {(isSet ? "set" : "not set"),-8} {(setting.Required ? "required" : "optional")}   {setting.Purpose}");
        }

        output.WriteLine(missing == 0
            ? "Every required setting is set."
            : $"{missing} required setting(s) not set. Fill them in secrets.json, or supply them from the environment.");

        return missing == 0 ? 0 : 1;
    }

    /// <summary>One setting the report names, and why a run wants it.</summary>
    internal sealed record Setting(string Name, bool Required, string Purpose);
}

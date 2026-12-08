using MindAttic.Vault.Databases;

namespace IdiotProof.Core.Hosting;

/// <summary>
/// The SQL databases IdiotProof lives in, and the connection strings used when nothing else is configured
/// (IP-T796). Every database is on the SQL Server on mindattic-01, so every node reads and writes the same data:
/// with no environment variable and no configuration entry, every host, the design-time factory and every research
/// run uses the MindAttic Vault Databases entry for it (<c>%APPDATA%\MindAttic\Databases\providers.json</c>, the
/// password sealed in the entry's <c>passwordFile</c>): <see cref="MainEntry"/>, <see cref="HistoryEntry"/> and
/// <see cref="ResearchEntry"/>. There is no LocalDB or localhost fallback any more: a missing entry throws, naming
/// what to add. A host that runs elsewhere still gets its own connection string through the environment variables
/// <c>ConnectionStrings__IdiotProof</c>, <c>ConnectionStrings__IdiotProofHistory</c> and
/// <c>ConnectionStrings__IdiotProofResearch</c>, which win over these.
/// </summary>
public static class CloudDatabases
{
    /// <summary>The Vault Databases entry of the trading database.</summary>
    public const string MainEntry = "IdiotProof";

    /// <summary>The Vault Databases entry of the history database.</summary>
    public const string HistoryEntry = "IdiotProofHistory";

    /// <summary>The Vault Databases entry of the research template (a run puts in its study's own database).</summary>
    public const string ResearchEntry = "IdiotProofResearch";

    /// <summary>The trading database: strategies, orders, the diary, the leader lease.</summary>
    public const string MainName = "IdiotProof";

    /// <summary>The permanent market history (minute bars, daily bars, news, filings).</summary>
    public const string HistoryName = "IdiotProof_History";

    /// <summary>Every research study's database starts with this (<c>IdiotProof_Research_GAP</c>, <c>_T375</c>, ...).</summary>
    public const string ResearchPrefix = "IdiotProof_Research_";

    /// <summary>The database the research template names; a run replaces it with its study's own.</summary>
    public const string ResearchTemplateName = "IdiotProof_Research";

    private const string ApplicationName = "IdiotProof";
    private const string Mars = "MultipleActiveResultSets=True;";

    /// <summary>Last resort of <see cref="CoreServiceRegistration.ResolveConnectionString"/> and of <c>dotnet ef</c>.</summary>
    public static string Main => FromVault(MainEntry, Mars);

    /// <summary>Last resort of <see cref="IdiotProof.Core.History.HistoryDatabase.FromEnvironment"/>.</summary>
    public static string History => FromVault(HistoryEntry, Mars + "Command Timeout=600;");

    /// <summary>Last resort of <see cref="ResearchDatabase.Template"/>.</summary>
    public static string ResearchTemplate => FromVault(ResearchEntry, Mars + "Command Timeout=600;");

    private static string FromVault(string entry, string extra)
    {
        var resolved = DatabaseRegistry.Default.Resolve(entry, ApplicationName);
        if (string.IsNullOrWhiteSpace(resolved))
            throw new InvalidOperationException(
                $"No connection string for IdiotProof's '{entry}' database: add the Databases entry '{entry}' to the MindAttic Vault " +
                $"(%APPDATA%\\MindAttic\\Databases\\providers.json, server mindattic-01) or set ConnectionStrings__{entry}.");
        return resolved.TrimEnd(';') + ";" + extra;
    }

    /// <summary>
    /// True for a database name that holds real data: the trading database, the history database, the research
    /// template name and any research study's database. Test helpers refuse these whatever server they are on.
    /// </summary>
    public static bool IsRealDatabaseName(string? name)
    {
        var n = name?.Trim() ?? "";
        return n.Equals(MainName, StringComparison.OrdinalIgnoreCase)
            || n.Equals(HistoryName, StringComparison.OrdinalIgnoreCase)
            || n.Equals(ResearchTemplateName, StringComparison.OrdinalIgnoreCase)
            || n.StartsWith(ResearchPrefix, StringComparison.OrdinalIgnoreCase);
    }
}

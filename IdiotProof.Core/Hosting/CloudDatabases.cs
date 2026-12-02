namespace IdiotProof.Core.Hosting;

/// <summary>
/// The local SQL databases IdiotProof lives in, and the connection strings used when nothing else is configured
/// (IP-T667; Azure SQL is gone, MAT-T297). With no environment variable and no configuration entry, every host,
/// the design-time factory and every research run lands on these.
/// <para>
/// The trading and research databases live on the LocalDB instance every dev machine already has
/// (<see cref="LocalServer"/>); the history database needs room a research run can fill fast, so it lives on the
/// full SQL Server at <see cref="HistoryServer"/> instead. Both use Windows integrated security, so the strings
/// carry no secret. A host that runs elsewhere (a server, a container) still gets its own connection string
/// through the environment variables <c>ConnectionStrings__IdiotProof</c>, <c>ConnectionStrings__IdiotProofHistory</c>
/// and <c>ConnectionStrings__IdiotProofResearch</c>, which win over these.
/// </para>
/// </summary>
public static class CloudDatabases
{
    /// <summary>The LocalDB instance the trading and research databases default to.</summary>
    public const string LocalServer = @"(localdb)\MSSQLLocalDB";

    /// <summary>The full SQL Server the history database defaults to (LocalDB is too small for it).</summary>
    public const string HistoryServer = "localhost";

    /// <summary>The trading database: strategies, orders, the diary, the leader lease.</summary>
    public const string MainName = "IdiotProof";

    /// <summary>The permanent market history (minute bars, daily bars, news, filings).</summary>
    public const string HistoryName = "IdiotProof_History";

    /// <summary>Every research study's database starts with this (<c>IdiotProof_Research_GAP</c>, <c>_T375</c>, ...).</summary>
    public const string ResearchPrefix = "IdiotProof_Research_";

    /// <summary>The database the research template names; a run replaces it with its study's own.</summary>
    public const string ResearchTemplateName = "IdiotProof_Research";

    private const string Tail = ";Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=True;";

    /// <summary>Last resort of <see cref="CoreServiceRegistration.ResolveConnectionString"/> and of <c>dotnet ef</c>.</summary>
    public const string Main = "Server=" + LocalServer + ";Database=" + MainName + Tail;

    /// <summary>Last resort of <see cref="IdiotProof.Core.History.HistoryDatabase.FromEnvironment"/>.</summary>
    public const string History = "Server=" + HistoryServer + ";Database=" + HistoryName + Tail + "Command Timeout=600;";

    /// <summary>Last resort of <see cref="ResearchDatabase.Template"/>.</summary>
    public const string ResearchTemplate = "Server=" + LocalServer + ";Database=" + ResearchTemplateName + Tail + "Command Timeout=600;";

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

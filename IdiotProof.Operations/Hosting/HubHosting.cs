namespace IdiotProof.Operations.Hosting;

/// <summary>
/// Host-level defaults the Hub decides before it builds (IP-T76/IP-T78), kept here so they are
/// testable without starting a Hub.
/// </summary>
public static class HubHosting
{
    /// <summary>The Windows service name the installer registers and the Hub reports.</summary>
    public const string ServiceName = "IdiotProof.Hub";

    /// <summary>MindAttic.Log application id: <c>%APPDATA%\MindAttic\Logging\IdiotProof.Hub\MindAttic.Log.db</c>.</summary>
    public const string LogApplication = "IdiotProof.Hub";

    /// <summary>
    /// The content root: the exe's folder when running as a service (the service control manager
    /// starts services in C:\Windows\System32, where appsettings.json and legion.json are not),
    /// else null to keep the default (the working directory, as with <c>dotnet run</c>).
    /// </summary>
    public static string? ContentRoot(bool isWindowsService, string baseDirectory) =>
        isWindowsService ? baseDirectory : null;

    /// <summary>
    /// Where the window mirror goes. An explicit <c>IDIOTPROOF_HUB_LOG</c> wins; a service has no
    /// window anyone sees, so it defaults to <c>…\Logs\hub-service.log</c> under the user's local
    /// app data (the service runs as the user); an interactive Hub with none set mirrors nothing.
    /// </summary>
    public static string? WindowLogPath(bool isWindowsService, string? configured, string localAppData) =>
        !string.IsNullOrWhiteSpace(configured) ? configured
        : isWindowsService ? Path.Combine(localAppData, "MindAttic", "IdiotProof", "Logs", "hub-service.log")
        : null;

    /// <summary>
    /// The deployed IdiotProof folder, <c>&lt;Release folder&gt;\IdiotProof</c> (MAT-T550, IP-T786): run.ps1 -Redeploy
    /// publishes <c>Hub\</c>, <c>Cli\</c> and <c>Mcp\</c> into it.
    /// </summary>
    public static string DeployFolder => Path.Combine(ReleaseFolder(Environment.GetEnvironmentVariable, ReadSetupFile), "IdiotProof");

    /// <summary>The published Hub exe, <c>&lt;Release folder&gt;\IdiotProof\Hub\idiotproof-hub.exe</c>.</summary>
    public static string PublishedHubExe => Path.Combine(DeployFolder, "Hub", "idiotproof-hub.exe");

    /// <summary>
    /// The machine's Release folder, resolved like MindAttic's shared <c>paths.ps1</c>: <c>MINDATTIC_RELEASE</c>, then
    /// <c>ReleaseFolder</c> in <c>%LOCALAPPDATA%\MindAttic\Setup\setup.json</c>, then <c>&lt;Temp folder&gt;\Apps</c>
    /// (<c>MINDATTIC_TEMP</c>, then setup.json <c>TempFolder</c>, then <c>R:\</c>).
    /// </summary>
    public static string ReleaseFolder(Func<string, string?> getEnvironmentVariable, Func<string?> readSetupFile)
    {
        var setup = readSetupFile();
        return Pick(getEnvironmentVariable("MINDATTIC_RELEASE"), SetupValue(setup, "ReleaseFolder"))
            ?? Path.Combine(Pick(getEnvironmentVariable("MINDATTIC_TEMP"), SetupValue(setup, "TempFolder")) ?? @"R:\", "Apps");

        static string? Pick(string? env, string? setupValue) =>
            !string.IsNullOrWhiteSpace(env) ? Normalize(env)
            : !string.IsNullOrWhiteSpace(setupValue) ? Normalize(setupValue)
            : null;

        static string Normalize(string path)
        {
            var p = path.Trim().TrimEnd('\\', '/');
            return p.Length == 2 && p[1] == ':' ? p + '\\' : p;
        }
    }

    private static string? SetupValue(string? json, string key)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object) return null;
            foreach (var property in doc.RootElement.EnumerateObject())
                if (string.Equals(property.Name, key, StringComparison.OrdinalIgnoreCase)
                    && property.Value.ValueKind == System.Text.Json.JsonValueKind.String)
                    return property.Value.GetString();
        }
        catch (System.Text.Json.JsonException) { }
        return null;
    }

    private static string? ReadSetupFile()
    {
        try
        {
            var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MindAttic", "Setup", "setup.json");
            return File.Exists(file) ? File.ReadAllText(file) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The Hub's MindAttic.Log database (<c>%APPDATA%\MindAttic\Logging\IdiotProof.Hub\MindAttic.Log.db</c>).</summary>
    public static string LogDatabasePath(string roamingAppData) =>
        IdiotProof.Core.Hosting.IdiotProofLog.DatabasePath(LogApplication, roamingAppData);
}

using IdiotProof.Core.Hosting;
using MindAttic.Vault.Databases;

namespace IdiotProof.Core.Tests;

public sealed class CloudDatabasesTests
{
    [TestCase(CloudDatabases.MainEntry)]
    [TestCase(CloudDatabases.HistoryEntry)]
    [TestCase(CloudDatabases.ResearchEntry)]
    public void MissingVaultEntry_FailsWithOneLineNamingIt(string entry)
    {
        var empty = new DatabaseRegistry(Path.Combine(TestContext.CurrentContext.WorkDirectory, "no-databases-" + Guid.NewGuid().ToString("N")));

        var error = Assert.Throws<InvalidOperationException>(() => CloudDatabases.FromVault(entry, "", empty))!;

        Assert.That(error.Message, Does.Contain($"Vault ConnectionStrings:{entry}:").And.Contain($"Databases entry '{entry}'"));
        Assert.That(error.Message, Does.Not.Contain("\n"));
    }
}

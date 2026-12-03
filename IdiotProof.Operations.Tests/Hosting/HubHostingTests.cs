using IdiotProof.Operations.Hosting;

namespace IdiotProof.Operations.Tests.Hosting;

/// <summary>IP-T76: as a Windows service the Hub roots itself at its exe folder and keeps a window log.</summary>
public class HubHostingTests
{
    [Test]
    public void ContentRoot_IsTheExeFolderOnlyAsAService()
    {
        Assert.That(HubHosting.ContentRoot(true, @"R:\Apps\IdiotProof\Hub\"), Is.EqualTo(@"R:\Apps\IdiotProof\Hub\"));
        Assert.That(HubHosting.ContentRoot(false, @"R:\Apps\IdiotProof\Hub\"), Is.Null);
    }

    [Test]
    public void ReleaseFolder_EnvThenSetupThenTempApps()
    {
        const string setup = """{ "ReleaseFolder": "E:\\Rel\\", "TempFolder": "T:\\" }""";
        Func<string, string?> env(string? release, string? temp = null) =>
            name => name == "MINDATTIC_RELEASE" ? release : name == "MINDATTIC_TEMP" ? temp : null;

        Assert.That(HubHosting.ReleaseFolder(env(@"X:\Apps\"), () => setup), Is.EqualTo(@"X:\Apps"));
        Assert.That(HubHosting.ReleaseFolder(env(null), () => setup), Is.EqualTo(@"E:\Rel"));
        Assert.That(HubHosting.ReleaseFolder(env(null), () => """{ "TempFolder": "T:\\" }"""), Is.EqualTo(@"T:\Apps"));
        Assert.That(HubHosting.ReleaseFolder(env(null, "Q:"), () => null), Is.EqualTo(@"Q:\Apps"));
        Assert.That(HubHosting.ReleaseFolder(env(null), () => null), Is.EqualTo(@"R:\Apps"));
    }

    [Test]
    public void WindowLog_ExplicitWins_ServiceDefaultsUnderTheUsersLocalAppData()
    {
        Assert.That(HubHosting.WindowLogPath(true, @"D:\logs\hub.log", @"C:\Users\me\AppData\Local"), Is.EqualTo(@"D:\logs\hub.log"));
        Assert.That(HubHosting.WindowLogPath(true, null, @"C:\Users\me\AppData\Local"),
            Is.EqualTo(Path.Combine(@"C:\Users\me\AppData\Local", "MindAttic", "IdiotProof", "Logs", "hub-service.log")));
        Assert.That(HubHosting.WindowLogPath(false, null, @"C:\Users\me\AppData\Local"), Is.Null);
    }
}

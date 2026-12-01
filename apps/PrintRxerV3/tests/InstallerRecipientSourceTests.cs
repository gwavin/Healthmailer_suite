
namespace PrintRxerV3.Tests;

public sealed class InstallerRecipientSourceTests
{
    [Test]
    public void Installer_does_not_seed_the_shared_recipient_list()
    {
        string source = ReadRepositoryFile("installers", "PrintRxerV3Installer", "PrintRxerInstaller.cs");

        Assert.Contains("Path.Combine(handoffRoot, \"recipients\")", source, StringComparison.Ordinal);
        Assert.Contains("Path.Combine(centralFolder, \"recipients.csv\")", source, StringComparison.Ordinal);
        Assert.Contains("RecipientCentralNotPresent", source, StringComparison.Ordinal);
        Assert.Contains("does not seed the shared recipient list", source, StringComparison.Ordinal);
        Assert.DoesNotContain("RecipientCentralSeededFromBundled", source, StringComparison.Ordinal);
        Assert.DoesNotContain("File.Copy(bundled, centralFile", source, StringComparison.Ordinal);
    }

    [Test]
    public void Installer_always_installs_local_bundled_fallback_and_can_populate_cache()
    {
        string source = ReadRepositoryFile("installers", "PrintRxerV3Installer", "PrintRxerInstaller.cs");

        Assert.Contains("\"bundled-recipients.csv\"", source, StringComparison.Ordinal);
        Assert.Contains("\"recipients.cache.csv\"", source, StringComparison.Ordinal);
        Assert.Contains("RecipientCsvValidator.LoadValidated(centralFile)", source, StringComparison.Ordinal);
        Assert.Contains("HardenFile(cacheDestination, FileSystemRights.Modify)", source, StringComparison.Ordinal);
        Assert.Contains("HardenFile(Path.Combine(recipientRoot, \"recipients.cache.csv\"), FileSystemRights.Modify)", source, StringComparison.Ordinal);
    }

    [Test]
    public void Bundled_recipients_template_has_no_live_addresses()
    {
        string repoRoot = FindRepoRoot();
        string csv = File.ReadAllText(Path.Combine(repoRoot, "assets", "recipients", "recipients.csv"));
        Assert.DoesNotContain("gavin.horan", csv, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("@hse.ie", csv, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("recipientId,displayName,email,active", csv, StringComparison.Ordinal);
        Assert.Equal(1, csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PrintRxerSuite.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return directory!.FullName;
    }

    private static string ReadRepositoryFile(params string[] relativeParts)
    {
        return File.ReadAllText(Path.Combine(new[] { FindRepoRoot() }.Concat(relativeParts).ToArray()));
    }
}

namespace PrintRxerSuiteInstaller;

internal static class SuitePaths
{
    public const string PrintRxerProgramDataRoot = @"C:\ProgramData\printRxer";
    public const string PrintRxerProgramFilesRoot = @"C:\Program Files\printRxer";
    public const string HealthMailerProgramDataRoot = @"C:\ProgramData\HealthMailer";
    public const string PrintRxerLogsRoot = @"C:\ProgramData\printRxer\logs";
    public const string HealthMailerLogsRoot = @"C:\ProgramData\HealthMailer\logs";
    public const string PrintRxerInstallerLogPath = @"C:\ProgramData\printRxer\logs\printRxerInstaller.log";
    public const string PrintRxerInstalledExePath = @"C:\Program Files\printRxer\printRxer.exe";
    public const string HealthMailerInstalledExePath = @"C:\ProgramData\HealthMailer\app\HealthMailer.exe";
    public const string HealthMailerConfigPath = @"C:\ProgramData\HealthMailer\healthmailer.settings.json";
    public const string PrintRxerConfigPath = @"C:\ProgramData\printRxer\config\printRxer.settings.json";

    public static string BundleRoot => AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
    public static string PayloadRoot => Path.Combine(BundleRoot, "payload");
    public static string SetupRoot => Path.Combine(PayloadRoot, "setup");
    public static string PrintRxerSetupPath => Path.Combine(SetupRoot, "printRxerSetup.exe");
    public static string HealthMailerSetupPath => Path.Combine(SetupRoot, "HealthMailerSetup.exe");
    public static string ToolsRoot => Path.Combine(PayloadRoot, "tools");
    public static string ValidationScriptPath => Path.Combine(ToolsRoot, "Test-PrintRxerSuiteHealth.ps1");
    public static string SupportBundleScriptPath => Path.Combine(ToolsRoot, "New-PrintRxerSupportBundle.ps1");
    public static string CaptureInstallScriptPath => Path.Combine(ToolsRoot, "Install-PrintRxerCapturePrinter.ps1");
    public static string SupportOutputRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        "printRxer-support-bundles");
}

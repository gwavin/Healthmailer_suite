using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text.Json;
using System.Windows.Forms;

namespace HealthMailerInstaller;

internal static class Program
{
    private const int Success = 0;
    private const int GeneralFailure = 1;
    private const int MissingRequiredArgument = 2;
    private const int InsufficientPermissions = 3;
    private const int HandoffUnavailable = 4;
    private const int HealthMailerPrerequisiteFailed = 5;
    private const int ValidationFailed = 7;

    [STAThread]
    [SupportedOSPlatform("windows")]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        bool uninstall = HasFlag(args, "--uninstall");
        bool removeData = HasFlag(args, "--remove-data");
        bool quiet = HasFlag(args, "--quiet");
        bool smokeTest = HasFlag(args, "--smoke-test");
        bool validate = HasFlag(args, "--validate");
        bool help = HasFlag(args, "--help") || HasFlag(args, "/?");
        bool nonInteractive = quiet || validate || smokeTest || help;
        bool useTempLog = uninstall && removeData;
        Action<string> log = message => WriteInstallLog(message, nonInteractive, useTempLog);

        try
        {
            string? argumentError = ValidateArguments(args);
            if (argumentError is not null)
            {
                log(argumentError);
                return MissingRequiredArgument;
            }

            if (help)
            {
                WriteHelp();
                return Success;
            }

            if (smokeTest)
            {
                return SmokeTest();
            }

            if (validate)
            {
                return Validate(log);
            }

            if (uninstall && (quiet || removeData))
            {
                bool installed = HealthMailerUninstaller.IsInstalled();
                bool hasLocalData = HealthMailerUninstaller.HasLocalData();
                if (!installed && !(removeData && hasLocalData))
                {
                    log("HealthMailer is not installed. Nothing to uninstall.");
                    return Success;
                }

                if (!IsAdministrator())
                {
                    log("HealthMailer uninstall requires administrator rights.");
                    return InsufficientPermissions;
                }

                if (installed || (removeData && hasLocalData))
                {
                    HealthMailerUninstaller.Uninstall(removeData, log);
                }

                if (HealthMailerUninstaller.IsInstalled())
                {
                    log("HealthMailer uninstall needs review. Windows still reports one or more installed HealthMailer components.");
                    return GeneralFailure;
                }

                if (removeData && HealthMailerUninstaller.HasLocalData())
                {
                    log("HealthMailer uninstall needs review. ProgramData was not fully removed.");
                    return GeneralFailure;
                }

                log("HealthMailer uninstall completed.");
                return Success;
            }

            if (uninstall)
            {
                Application.Run(new UninstallForm());
                return Success;
            }

            if (quiet)
            {
                string? handoffRoot = GetOption(args, "--handoff-root");
                if (string.IsNullOrWhiteSpace(handoffRoot))
                {
                    log("Missing required argument: --handoff-root");
                    return MissingRequiredArgument;
                }

                if (GetOption(args, "--send-mail") is null)
                {
                    log("Missing required argument: --send-mail true|false");
                    return MissingRequiredArgument;
                }

                if (!TryGetBoolOption(args, "--send-mail", out bool sendMail, out string? error))
                {
                    log(error ?? "Invalid --send-mail value.");
                    return MissingRequiredArgument;
                }

                if (sendMail && GetOption(args, "--live-sending-approved") is null)
                {
                    log("Missing required argument: --live-sending-approved true|false (required when --send-mail true).");
                    return MissingRequiredArgument;
                }

                if (!TryGetBoolOption(args, "--live-sending-approved", out bool liveSendingApproved, out error))
                {
                    if (sendMail)
                    {
                        log(error ?? "Invalid --live-sending-approved value.");
                        return MissingRequiredArgument;
                    }

                    liveSendingApproved = false;
                }

                if (!TryGetIntOption(args, "--sent-prescription-retention-days", defaultValue: 14, out int retentionDays, out error))
                {
                    log(error ?? "Invalid --sent-prescription-retention-days value.");
                    return MissingRequiredArgument;
                }

                HealthMailerInstallerEngine.Install(new InstallOptions(handoffRoot, SendMail: sendMail, LiveSendingApproved: liveSendingApproved, SentPrescriptionRetentionDays: retentionDays), log);
                log("HealthMailer quiet install completed.");
                return Success;
            }

            Application.Run(new InstallForm());
            return Success;
        }
        catch (Exception ex)
        {
            log("ERROR: " + ex);
            if (!nonInteractive)
            {
                MessageBox.Show(ex.Message, "HealthMailer setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }

            return MapExitCode(ex);
        }
    }

    private static int SmokeTest()
    {
        if (!Directory.Exists(InstallerPaths.PayloadPublishRoot))
        {
            Console.WriteLine("MISS " + InstallerPaths.PayloadPublishRoot);
            return MissingRequiredArgument;
        }

        Console.WriteLine("OK   " + InstallerPaths.PayloadPublishRoot);
        return Success;
    }

    private static int Validate(Action<string> log)
    {
        List<string> failures = new();
        log("Validation running as Environment user: " + Environment.UserDomainName + "\\" + Environment.UserName);
        log("Validation running as Windows identity: " + WindowsIdentity.GetCurrent().Name);
        if (!File.Exists(InstallerPaths.InstalledExePath)) { failures.Add("Missing HealthMailer executable: " + InstallerPaths.InstalledExePath); }
        if (!File.Exists(InstallerPaths.ConfigPath)) { failures.Add("Missing HealthMailer config: " + InstallerPaths.ConfigPath); }
        if (!Directory.Exists(InstallerPaths.ProgramDataRoot)) { failures.Add("Missing ProgramData root: " + InstallerPaths.ProgramDataRoot); }
        if (!Directory.Exists(Path.Combine(InstallerPaths.ProgramDataRoot, "logs"))) { failures.Add("Missing logs folder: " + Path.Combine(InstallerPaths.ProgramDataRoot, "logs")); }

        string? handoffRoot = TryReadConfigString(InstallerPaths.ConfigPath, "HandoffRoot");
        if (!string.IsNullOrWhiteSpace(handoffRoot))
        {
            log("Configured handoff root: " + handoffRoot);
            if (!Directory.Exists(handoffRoot))
            {
                failures.Add("Configured handoff folder is not reachable: " + handoffRoot);
            }
        }

        string taskState = GetScheduledTaskPrincipal(InstallerPaths.TaskName);
        if (!string.IsNullOrWhiteSpace(taskState))
        {
            log("Scheduled task principal for " + InstallerPaths.TaskName + ": " + taskState);
        }

        if (!taskState.Contains("present", StringComparison.OrdinalIgnoreCase)) { failures.Add("HealthMailer scheduled task is not installed."); }

        if (Directory.Exists(InstallerPaths.ProgramFilesRoot))
        {
            try
            {
                InstallerSecurity.VerifyApplicationDirectory(InstallerPaths.ProgramFilesRoot);
                log("HealthMailer application binary folder ACL validation succeeded.");
            }
            catch (FatalSecurityException ex)
            {
                failures.Add(ex.Message);
            }
        }

        foreach (string failure in failures)
        {
            log("VALIDATION: " + failure);
        }

        if (failures.Count > 0)
        {
            return ValidationFailed;
        }

        log("Running installed HealthMailer runtime validation.");
        ProcessRunner.ProcessResult runtimeValidation;
        try
        {
            runtimeValidation = ProcessRunner.RunForResult(
                InstallerPaths.InstalledExePath,
                "--validate --config \"" + InstallerPaths.ConfigPath + "\"");
        }
        catch (Exception ex)
        {
            log("VALIDATION: Could not run installed HealthMailer runtime validation. " + ex.Message);
            return ValidationFailed;
        }

        if (!string.IsNullOrWhiteSpace(runtimeValidation.Output))
        {
            foreach (string line in runtimeValidation.Output.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries))
            {
                log("RUNTIME VALIDATION: " + line);
            }
        }

        if (runtimeValidation.ExitCode != 0)
        {
            log("VALIDATION: Installed HealthMailer runtime validation failed with exit code " + runtimeValidation.ExitCode + ".");
            return ValidationFailed;
        }

        log("HealthMailer validation succeeded.");
        return Success;
    }

    private static string GetScheduledTaskPrincipal(string taskName)
    {
        string escaped = taskName.Replace("'", "''", StringComparison.Ordinal);
        return ProcessRunner.PowerShell(@"
$task = Get-ScheduledTask -TaskName '" + escaped + @"' -ErrorAction SilentlyContinue
if ($task) {
  'present user=' + $task.Principal.UserId + ' logonType=' + $task.Principal.LogonType + ' runLevel=' + $task.Principal.RunLevel
}
", requireSuccess: false);
    }

    private static string? TryReadConfigString(string path, string propertyName)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
            return document.RootElement.TryGetProperty(propertyName, out JsonElement value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static bool IsAdministrator()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        WindowsPrincipal principal = new(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static int MapExitCode(Exception ex)
    {
        if (ex is UnauthorizedAccessException) { return InsufficientPermissions; }
        if (ex is DirectoryNotFoundException or FileNotFoundException) { return MissingRequiredArgument; }
        if (ex.Message.Contains("handoff", StringComparison.OrdinalIgnoreCase) && ex is IOException) { return HandoffUnavailable; }
        if (ex.Message.Contains("Outlook", StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("HealthMailer", StringComparison.OrdinalIgnoreCase)) { return HealthMailerPrerequisiteFailed; }
        return GeneralFailure;
    }

    private static void WriteHelp()
    {
        Console.WriteLine("""
HealthMailerSetup.exe

Usage:
  HealthMailerSetup.exe --quiet --handoff-root <path> --send-mail true|false [--live-sending-approved true|false] [--sent-prescription-retention-days <days>]
  HealthMailerSetup.exe --uninstall --quiet [--remove-data]
  HealthMailerSetup.exe --validate
  HealthMailerSetup.exe --help

Exit codes:
  0 success
  1 general failure
  2 missing required argument
  3 insufficient permissions
  4 handoff folder unavailable
  5 Outlook/HealthMailer prerequisite failed
  7 validation failed
  8 cancelled by user
""");
    }

    private static bool HasFlag(string[] args, string name) => args.Any(arg => string.Equals(arg, name, StringComparison.OrdinalIgnoreCase));

    private static string? ValidateArguments(string[] args)
    {
        string[] primaryModes = ["--uninstall", "--validate", "--smoke-test", "--help"];
        int suppliedModes = args.Count(arg => primaryModes.Any(mode => string.Equals(arg, mode, StringComparison.OrdinalIgnoreCase)));
        if (suppliedModes > 1)
        {
            return "Only one primary mode may be supplied.";
        }

        if (HasOptionWithoutValue(args, "--handoff-root"))
        {
            return "--handoff-root requires a value.";
        }

        if (HasOptionWithoutValue(args, "--send-mail"))
        {
            return "--send-mail requires true or false.";
        }

        if (HasOptionWithoutValue(args, "--live-sending-approved"))
        {
            return "--live-sending-approved requires true or false.";
        }

        if (HasOptionWithoutValue(args, "--sent-prescription-retention-days"))
        {
            return "--sent-prescription-retention-days requires a whole number of days. Use 0 to retain sent prescription PDFs indefinitely.";
        }

        return null;
    }

    private static string? GetOption(string[] args, string name)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }

    private static bool HasOptionWithoutValue(string[] args, string name)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (!string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return i == args.Length - 1 || args[i + 1].StartsWith("-", StringComparison.Ordinal);
        }

        return false;
    }

    private static bool TryGetBoolOption(string[] args, string name, out bool value, out string? error)
    {
        string? text = GetOption(args, name);
        if (string.IsNullOrWhiteSpace(text))
        {
            value = false;
            error = name + " must be true or false.";
            return false;
        }

        if (bool.TryParse(text, out value))
        {
            error = null;
            return true;
        }

        error = name + " must be true or false.";
        return false;
    }

    private static bool TryGetIntOption(string[] args, string name, int defaultValue, out int value, out string? error)
    {
        string? text = GetOption(args, name);
        if (string.IsNullOrWhiteSpace(text))
        {
            value = defaultValue;
            error = null;
            return true;
        }

        if (int.TryParse(text, out value) && value >= 0)
        {
            error = null;
            return true;
        }

        error = name + " must be 0 or a positive whole number of days.";
        return false;
    }

    private static void WriteInstallLog(string message, bool echo, bool useTempLog = false)
    {
        try
        {
            string logRoot = useTempLog
                ? Path.Combine(Path.GetTempPath(), "HealthMailer")
                : Path.Combine(InstallerPaths.ProgramDataRoot, "logs");
            Directory.CreateDirectory(logRoot);
            string line = "[" + DateTimeOffset.Now.ToString("O") + "] " + message;
            File.AppendAllText(Path.Combine(logRoot, "HealthMailerInstaller.log"), line + Environment.NewLine);
            if (echo)
            {
                Console.WriteLine(message);
            }
        }
        catch
        {
            if (echo)
            {
                Console.WriteLine(message);
            }
        }
    }
}

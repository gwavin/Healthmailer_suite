namespace PrintRxer.Shared;

internal static class WindowsPowerShellHost
{
    public static string ExecutablePath
    {
        get
        {
            string systemDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System);
            if (string.IsNullOrWhiteSpace(systemDirectory))
            {
                systemDirectory = Path.Combine(Environment.GetEnvironmentVariable("WINDIR") ?? @"C:\Windows", "System32");
            }

            return Path.Combine(systemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        }
    }

    public static string SafeWorkingDirectory
    {
        get
        {
            string systemDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System);
            if (!string.IsNullOrWhiteSpace(systemDirectory))
            {
                return systemDirectory;
            }

            return Path.GetDirectoryName(ExecutablePath) ?? AppContext.BaseDirectory;
        }
    }

    public static string CommandArguments(string command, bool nonInteractive = false)
    {
        string escaped = command.Replace("\"", "\\\"", StringComparison.Ordinal);
        string prefix = nonInteractive ? "-NoProfile -NonInteractive -Command \"" : "-NoProfile -Command \"";
        return prefix + escaped + "\"";
    }

    public static string FileArguments(string scriptPath, string arguments = "", bool nonInteractive = false)
    {
        string prefix = nonInteractive ? "-NoProfile -NonInteractive -File \"" : "-NoProfile -File \"";
        string value = prefix + scriptPath + "\"";
        if (!string.IsNullOrWhiteSpace(arguments))
        {
            value += " " + arguments;
        }

        return value;
    }
}

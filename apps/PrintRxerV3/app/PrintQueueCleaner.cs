using System.Diagnostics;
using PrintRxer.Shared;

namespace PrintRxerV3.App;

public static class PrintQueueCleaner
{
    public static void RemoveCompletedPrintRxerJobs()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string command = "Get-PrintJob -PrinterName 'printRxer' -ErrorAction SilentlyContinue | " +
            "Where-Object { $_.JobStatus -match 'Complete' -and (Get-Date).Subtract($_.TimeSubmitted).TotalMinutes -gt 5 } | " +
            "Remove-PrintJob -ErrorAction SilentlyContinue";
        using Process? process = Process.Start(new ProcessStartInfo
        {
            FileName = WindowsPowerShellHost.ExecutablePath,
            Arguments = WindowsPowerShellHost.CommandArguments(command),
            WorkingDirectory = WindowsPowerShellHost.SafeWorkingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        });

        if (process is null)
        {
            throw new InvalidOperationException("Could not start PowerShell for print queue cleanup.");
        }

        process.WaitForExit(10000);
        if (!process.HasExited)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch
            {
            }

            throw new TimeoutException("Print queue cleanup timed out.");
        }
    }
}

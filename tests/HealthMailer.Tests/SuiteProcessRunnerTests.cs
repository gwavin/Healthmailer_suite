using System.Collections.Concurrent;
using PrintRxerSuiteInstaller;

namespace HealthMailer.Tests;

public sealed class SuiteProcessRunnerTests
{
    [Test]
    public void Captures_both_streams_and_final_lines_with_exit_code()
    {
        var progress = new RecordingProgress();
        ProcessResult result = ProcessRunner.RunForResult("powershell.exe",
            "-NoProfile -NonInteractive -Command \"1..100 | ForEach-Object { [Console]::Out.WriteLine('out-' + $_); [Console]::Error.WriteLine('err-' + $_) }; exit 7\"",
            progress: progress, timeout: TimeSpan.FromSeconds(30));
        Assert.Equal(7, result.ExitCode);
        Assert.Equal(200, progress.Lines.Count);
        Assert.Contains("out-100", result.Output);
        Assert.Contains("err-100", result.Output);
    }

    [Test]
    public void Timeout_stops_a_stalled_check_after_reporting_progress()
    {
        var progress = new RecordingProgress();
        Assert.Throws<TimeoutException>(() => ProcessRunner.RunForResult("powershell.exe",
            "-NoProfile -NonInteractive -Command \"Write-Output 'Starting fake check'; Start-Sleep -Seconds 60\"",
            progress: progress, timeout: TimeSpan.FromSeconds(3)));
        Assert.Contains(progress.Lines, line => line == "Starting fake check");
    }

    private sealed class RecordingProgress : IProgress<string>
    {
        public ConcurrentQueue<string> Lines { get; } = new();
        public void Report(string value) => Lines.Enqueue(value);
    }
}

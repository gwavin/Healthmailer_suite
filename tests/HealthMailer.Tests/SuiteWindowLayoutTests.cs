using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using PrintRxerSuiteInstaller;

namespace HealthMailer.Tests;

public sealed class SuiteWindowLayoutTests
{
    [Test]
    public void Buttons_and_posture_toolbar_keep_bounds_and_labels_while_busy_at_default_and_minimum_sizes()
    {
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                using var form = new SuiteInstallerForm();
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-30000, -30000);
                form.ShowInTaskbar = false;
                form.Show();
                var buttons = (Button[])typeof(SuiteInstallerForm).GetField("_buttons", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
                var toolbarButtons = (Button[])typeof(SuiteInstallerForm).GetField("_toolbarButtons", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
                var sessionBadge = (Label)typeof(SuiteInstallerForm).GetField("_sessionBadge", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
                var printRxerBadge = (Label)typeof(SuiteInstallerForm).GetField("_printRxerBadge", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
                var healthMailerBadge = (Label)typeof(SuiteInstallerForm).GetField("_healthMailerBadge", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
                var results = (TextBox)typeof(SuiteInstallerForm).GetField("_statusText", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
                MethodInfo setBusy = typeof(SuiteInstallerForm).GetMethod("SetBusy", BindingFlags.Instance | BindingFlags.NonPublic)!;

                Assert.False(string.IsNullOrWhiteSpace(sessionBadge.Text));
                Assert.StartsWith("printRxer:", printRxerBadge.Text, StringComparison.Ordinal);
                Assert.StartsWith("HealthMailer:", healthMailerBadge.Text, StringComparison.Ordinal);
                Assert.Equal(2, toolbarButtons.Length);
                Assert.Contains(toolbarButtons, b => b.Text == "Copy output");
                Assert.Contains(toolbarButtons, b => b.Text == "Save report...");

                foreach (Size size in new[] { form.Size, form.MinimumSize })
                {
                    form.Size = size;
                    form.PerformLayout();
                    Assert.True(results.Height >= 80, "Validation results must have room for multiple lines.");
                    var before = buttons.Select(button => (button.Bounds, button.Text)).ToArray();
                    setBusy.Invoke(form, [true]);
                    form.PerformLayout();
                    for (int index = 0; index < buttons.Length; index++)
                    {
                        Assert.Equal(before[index], (buttons[index].Bounds, buttons[index].Text));
                        Assert.True(buttons[index].Height >= 48);
                        Assert.False(buttons[index].Enabled);
                    }
                    Assert.All(toolbarButtons, button => Assert.False(button.Enabled));
                    setBusy.Invoke(form, [false]);
                    Assert.All(buttons, button => Assert.True(button.Enabled));
                    Assert.All(toolbarButtons, button => Assert.True(button.Enabled));
                    using Bitmap bitmap = new(form.Width, form.Height);
                    form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
                    string path = Path.Combine(Path.GetTempPath(), "HealthMailer-suite-layout-" + size.Width + ".png");
                    bitmap.Save(path);
                    Console.WriteLine("Layout preview: " + path);
                }
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw failure;
    }

    [Test]
    public void Suite_health_and_release_bundle_scripts_include_extended_diagnostics_and_signing_stage()
    {
        string directory = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(directory, "PrintRxerSuite.slnx")))
        {
            directory = Directory.GetParent(directory)?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
        }

        string healthScript = File.ReadAllText(Path.Combine(directory, "tools", "Test-PrintRxerSuiteHealth.ps1"));
        Assert.Contains("SystemFreeDiskGb", healthScript, StringComparison.Ordinal);
        Assert.Contains("PrintRxerCaptureQueue", healthScript, StringComparison.Ordinal);
        Assert.Contains("HealthMailerMode", healthScript, StringComparison.Ordinal);
        Assert.Contains("OutlookComState", healthScript, StringComparison.Ordinal);

        string bundleScript = File.ReadAllText(Path.Combine(directory, "tools", "New-PrintRxerSuiteReleaseBundle.ps1"));
        Assert.Contains("SignCertThumbprint", bundleScript, StringComparison.Ordinal);
        Assert.Contains("Invoke-BundleCodeSigning", bundleScript, StringComparison.Ordinal);
        Assert.Contains("SigningState:", bundleScript, StringComparison.Ordinal);
    }
}

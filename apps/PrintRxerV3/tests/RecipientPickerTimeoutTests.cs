using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Windows.Forms;
using PrintRxerV3.App;
using PrintRxerV3.Capture;
using PrintRxerV3.Recipients;

namespace PrintRxerV3.Tests;

public sealed class RecipientPickerTimeoutTests
{
    [Test]
    public void ShouldAutoClose_after_timeout_when_selection_not_completed()
    {
        DateTimeOffset shownAt = DateTimeOffset.UtcNow;

        Assert.True(RecipientPickerTimeout.ShouldAutoClose(shownAt, shownAt.AddMinutes(3).AddSeconds(1), selectionCompleted: false));
    }

    [Test]
    public void ShouldAutoClose_does_not_close_before_timeout_or_after_selection()
    {
        DateTimeOffset shownAt = DateTimeOffset.UtcNow;

        Assert.False(RecipientPickerTimeout.ShouldAutoClose(shownAt, shownAt.AddMinutes(2), selectionCompleted: false));
        Assert.False(RecipientPickerTimeout.ShouldAutoClose(shownAt, shownAt.AddMinutes(4), selectionCompleted: true));
    }

    [TestCase(1)]
    [TestCase(400)]
    [TestCase(900)]
    public void Splitter_layout_calculation_stays_within_valid_bounds(int width)
    {
        RecipientPickerSplitterLayout layout = RecipientPickerLayout.CalculateMainSplitter(width, splitterWidth: 5);

        Assert.True(layout.Panel1MinSize >= 0);
        Assert.True(layout.Panel2MinSize >= 0);
        Assert.True(layout.SplitterDistance >= layout.Panel1MinSize);
        Assert.True(layout.SplitterDistance <= Math.Max(width, 1) - layout.Panel2MinSize);
    }

    [Test]
    public void Recipient_picker_no_longer_exposes_redundant_document_name_field()
    {
        string repoRoot = FindRepoRoot();
        string source = File.ReadAllText(Path.Combine(repoRoot, "apps", "PrintRxerV3", "app", "RecipientSelectionDialog.cs"));

        Assert.DoesNotContain("TextBox _documentNameBox", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Document name", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Use suggested wording", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Use suggested filename", source, StringComparison.Ordinal);
        Assert.Contains("DocumentName = DocumentDefaults.Create(_selectedDocumentKind, _context).DocumentName", source, StringComparison.Ordinal);
    }

    [Test]
    public void Recipient_picker_avoids_file_locks_and_destroys_native_icon_handles()
    {
        string repoRoot = FindRepoRoot();
        string source = File.ReadAllText(Path.Combine(repoRoot, "apps", "PrintRxerV3", "app", "RecipientSelectionDialog.cs"));
        string alertSource = File.ReadAllText(Path.Combine(repoRoot, "apps", "PrintRxerV3", "app", "WindowsInformationAlert.cs"));

        Assert.DoesNotContain("Image.FromFile", source, StringComparison.Ordinal);
        Assert.Contains("DestroyIcon", source, StringComparison.Ordinal);
        Assert.Contains("ExtendPrivacyTimeout", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Thread.Sleep(5500)", alertSource, StringComparison.Ordinal);
    }

    [Test]
    public void Recipient_picker_and_document_preview_render_cleanly_and_extend_timeout()
    {
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                RecipientRecord[] recipients =
                [
                    new RecipientRecord
                    {
                        RecipientName = "St. Vincent's Community Pharmacy",
                        EmailAddress = "svcp.dispensary@healthmail.ie",
                        Aliases = ["SVCP", "Merrion Road", "Dispensary"],
                        SearchTerms = ["SVCP", "Merrion Road", "Dispensary"],
                        SearchText = "st. vincent's community pharmacy svcp.dispensary@healthmail.ie svcp merrion road dispensary"
                    },
                    new RecipientRecord
                    {
                        RecipientName = "Rotunda Maternal Medicine Clinic",
                        EmailAddress = "maternal.medicine@rotunda.ie",
                        Aliases = ["Maternal Med", "Antenatal"],
                        SearchTerms = ["Maternal Med", "Antenatal"],
                        SearchText = "rotunda maternal medicine clinic maternal.medicine@rotunda.ie maternal med antenatal"
                    }
                ];

                CapturedPrintJobContext context = new()
                {
                    CaptureDirectory = Path.GetTempPath(),
                    PayloadPath = Path.Combine(Path.GetTempPath(), "sample.xps"),
                    DocumentName = "Discharge Prescription",
                    PrinterName = "printRxer",
                    PrintJobId = "42",
                    SubmittingUser = "dr.murphy",
                    CapturedAtUtc = DateTimeOffset.UtcNow,
                    PatientName = "Jane O'Connor",
                    Mrn = "MRN-884210",
                    PrescribedBy = "Dr. Aoife Murphy"
                };

                using RecipientSelectionDialog picker = new(recipients, context, () => { }, "central list");
                picker.TopMost = false;
                picker.StartPosition = FormStartPosition.Manual;
                picker.Location = new Point(-30000, -30000);
                picker.ShowInTaskbar = false;
                picker.Show();
                picker.PerformLayout();

                FieldInfo startedField = typeof(RecipientSelectionDialog).GetField("_autoCloseStartedAtUtc", BindingFlags.Instance | BindingFlags.NonPublic)!;
                FieldInfo countdownField = typeof(RecipientSelectionDialog).GetField("_countdownLabel", BindingFlags.Instance | BindingFlags.NonPublic)!;
                MethodInfo extendMethod = typeof(RecipientSelectionDialog).GetMethod("ExtendPrivacyTimeout", BindingFlags.Instance | BindingFlags.NonPublic)!;

                startedField.SetValue(picker, DateTimeOffset.UtcNow.AddMinutes(-2).AddSeconds(-30));
                extendMethod.Invoke(picker, [TimeSpan.FromMinutes(2)]);
                var countdownLabel = (Label)countdownField.GetValue(picker)!;
                Assert.Contains("02:", countdownLabel.Text, StringComparison.Ordinal);

                using (Bitmap pickerBitmap = new(picker.Width, picker.Height))
                {
                    picker.DrawToBitmap(pickerBitmap, new Rectangle(Point.Empty, picker.Size));
                    string pickerPath = Path.Combine(Path.GetTempPath(), "printRxer-picker-preview.png");
                    pickerBitmap.Save(pickerPath);
                    Console.WriteLine("Picker preview: " + pickerPath);
                }

                byte[] samplePageBytes;
                using (Bitmap page = new(900, 1260))
                using (Graphics g = Graphics.FromImage(page))
                using (MemoryStream ms = new())
                {
                    g.Clear(Color.White);
                    using Font headerFont = new("Segoe UI", 22, FontStyle.Bold);
                    using Font bodyFont = new("Segoe UI", 14, FontStyle.Regular);
                    g.DrawString("SAMPLE HOSPITAL PRESCRIPTION", headerFont, Brushes.DarkSlateBlue, new PointF(60, 70));
                    g.DrawString("Patient: Jane O'Connor   |   MRN: MRN-884210", bodyFont, Brushes.Black, new PointF(60, 130));
                    g.DrawString("Rx: Aspirin 75 mg EC — Take ONE tablet once daily", bodyFont, Brushes.Black, new PointF(60, 210));
                    page.Save(ms, ImageFormat.Jpeg);
                    samplePageBytes = ms.ToArray();
                }

                using DocumentPreviewForm preview = new([samplePageBytes, samplePageBytes]);
                preview.StartPosition = FormStartPosition.Manual;
                preview.Location = new Point(-30000, -30000);
                preview.Show();
                preview.PerformLayout();
                using (Bitmap previewBitmap = new(preview.Width, preview.Height))
                {
                    preview.DrawToBitmap(previewBitmap, new Rectangle(Point.Empty, preview.Size));
                    string previewPath = Path.Combine(Path.GetTempPath(), "printRxer-doc-preview.png");
                    previewBitmap.Save(previewPath);
                    Console.WriteLine("Doc preview: " + previewPath);
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            throw failure;
        }
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "PrintRxerSuite.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not find repository root.");
    }
}

using System.Text.Json;

namespace HealthMailer;

public sealed class PackageProcessor
{
    private readonly HealthMailerConfig _config;
    private readonly IMailHandoff _mailHandoff;
    private readonly ProcessingAuditWriter _auditWriter = new();
    private readonly ProcessedPackageLedger _ledger;
    private readonly Action<string> _log;

    public PackageProcessor(HealthMailerConfig config, IMailHandoff mailHandoff, Action<string> log)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _mailHandoff = mailHandoff ?? throw new ArgumentNullException(nameof(mailHandoff));
        _log = log ?? (_ => { });
        _ledger = new ProcessedPackageLedger(_config.LedgerPath);
    }

    public int ProcessAvailablePackages()
    {
        _config.EnsureDirectories();
        CleanupSentPrescriptionArchives();
        try
        {
            if (!Directory.Exists(_config.HandoffRoot))
            {
                _log("HealthMailer handoff folder is unavailable: " + _config.HandoffRoot);
                return 0;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            _log("HealthMailer handoff folder check failed: " + ex.Message);
            return 0;
        }

        int processed = 0;
        IEnumerable<string> packageDirectories;
        try
        {
            packageDirectories = Directory.EnumerateDirectories(_config.HandoffRoot).OrderBy(path => Directory.GetCreationTimeUtc(path)).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            _log("HealthMailer handoff folder enumeration failed: " + ex.Message);
            return 0;
        }

        foreach (string packageDirectory in packageDirectories)
        {
            if (TryProcessPackage(packageDirectory))
            {
                processed++;
            }
        }

        return processed;
    }

    public bool TryProcessPackage(string packageDirectory)
    {
        string name = Path.GetFileName(packageDirectory);
        if (name.StartsWith(".", StringComparison.Ordinal) || !File.Exists(Path.Combine(packageDirectory, "READY")))
        {
            return false;
        }

        PackageClaim? claim = TryClaimPackage(packageDirectory);
        if (claim is null)
        {
            return false;
        }

        try
        {
            PackageLoadResult loadResult = HandoffPackageLoader.TryLoad(packageDirectory);
            if (!loadResult.Success || loadResult.Package is null)
            {
                RequestAttachmentMetadata metadata = TryReadRequestMetadata(packageDirectory);
                WriteAndArchive(packageDirectory, CreateResult(name, PackageOutcome.ValidationFailed, loadResult.Error) with
                {
                    DocumentKind = metadata.DocumentKind,
                    DocumentName = metadata.DocumentName,
                    AttachmentDisplayName = metadata.AttachmentDisplayName
                }, _config.QuarantineRoot, claim);
                _log($"Validation failed for package {name}: {loadResult.Error}");
                return true;
            }

            DeliveryPackage package = loadResult.Package;
            if (_ledger.HasSent(package))
            {
                ProcessingResult duplicate = CreateResult(package, PackageOutcome.Duplicate, "Package ID or completed package hash was already sent.", mailSent: false, chartCopied: false);
                WriteAndArchive(packageDirectory, duplicate, _config.QuarantineRoot, claim);
                _log($"Duplicate package quarantined: {package.PackageId}");
                return true;
            }

            if (!TryValidateRecipientForSendBoundary(package.RecipientEmail, _config.AllowedRecipientDomains, out string recipientError))
            {
                ProcessingResult rejected = CreateResult(package, PackageOutcome.RecipientRejected, recipientError, mailSent: false, chartCopied: false);
                WriteAndArchive(packageDirectory, rejected, _config.QuarantineRoot, claim);
                _log($"Recipient rejected for package {package.PackageId}: {recipientError}");
                return true;
            }

            if (!_config.SendMail)
            {
                ProcessingResult noSend = CreateResult(package, PackageOutcome.ValidatedNoSend, "Package validated. SendMail is false; no email was sent.", mailSent: false, chartCopied: false);
                WriteAndArchive(packageDirectory, noSend, _config.ValidatedNoSendRoot, claim);
                _log($"Validated package without sending mail: {package.PackageId}");
                return true;
            }

            if (!_config.ConfigCreatedByInstaller || !_config.LiveSendingApproved)
            {
                ProcessingResult notApproved = CreateResult(package, PackageOutcome.ValidationFailed, "Live sending is not approved by installer-created configuration.", mailSent: false, chartCopied: false);
                WriteAndArchive(packageDirectory, notApproved, _config.QuarantineRoot, claim);
                _log($"Live sending not approved for package {package.PackageId}");
                return true;
            }

            if (_config.SendMail)
            {
                _mailHandoff.Send(package);
            }

            ProcessingResult sent = CreateResult(package, PackageOutcome.Sent, "Package processed.", mailSent: true, chartCopied: false, chartCopyPath: string.Empty);
            _ledger.Append(sent);
            WriteAndArchive(packageDirectory, sent, _config.SentRoot, claim);
            _log($"Processed package {package.PackageId} for {package.RecipientEmail}");
            return true;
        }
        catch (Exception ex)
        {
            PackageLoadResult loadResult = HandoffPackageLoader.TryLoad(packageDirectory);
            ProcessingResult failed = loadResult.Package is null
                ? CreateResult(name, PackageOutcome.Failed, SafePackageMessage(PackageOutcome.Failed))
                : CreateResult(loadResult.Package, PackageOutcome.MailFailed, SafePackageMessage(PackageOutcome.MailFailed), mailSent: false, chartCopied: false);
            if (loadResult.Package is not null)
            {
                _ledger.Append(failed);
            }

            WriteAndArchive(packageDirectory, failed, _config.FailedRoot, claim);
            _log($"Package failed for {name}: {ex}");
            return true;
        }
        finally
        {
            claim.Dispose();
        }
    }

    private PackageClaim? TryClaimPackage(string packageDirectory)
    {
        string lockPath = Path.Combine(packageDirectory, ".healthmailer.lock");
        try
        {
            FileStream lockStream = new(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            if (lockStream.Length > 0 && IsActiveHealthMailerLockOwner(lockStream))
            {
                lockStream.Dispose();
                return null;
            }

            lockStream.SetLength(0);
            lockStream.Position = 0;
            byte[] processId = System.Text.Encoding.UTF8.GetBytes(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture) + Environment.NewLine);
            lockStream.Write(processId);
            lockStream.Flush(flushToDisk: true);
            return new PackageClaim(lockPath, lockStream);
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static string SafePackageMessage(PackageOutcome outcome)
    {
        return outcome switch
        {
            PackageOutcome.MailFailed => "Internal mail dispatcher error. See local HealthMailer logs for technical details.",
            PackageOutcome.ChartCopyFailed => "Chart copy failed after mail processing. See local HealthMailer logs for technical details.",
            _ => "Internal package processing error. See local HealthMailer logs for technical details."
        };
    }

    private static bool IsActiveHealthMailerLockOwner(FileStream lockStream)
    {
        lockStream.Position = 0;
        byte[] buffer = new byte[lockStream.Length];
        lockStream.ReadExactly(buffer);
        string content = System.Text.Encoding.UTF8.GetString(buffer).Trim();
        lockStream.Position = 0;
        if (!int.TryParse(content, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int processId))
        {
            return true;
        }

        try
        {
            using System.Diagnostics.Process process = System.Diagnostics.Process.GetProcessById(processId);
            return process.ProcessName.Equals("HealthMailer", StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return true;
        }
    }

    private void WriteAndArchive(string packageDirectory, ProcessingResult result, string archiveRoot, PackageClaim claim)
    {
        _auditWriter.WriteTerminalRecords(packageDirectory, result, _config);
        claim.Release();
        MoveToArchive(packageDirectory, archiveRoot);
    }

    private void CleanupSentPrescriptionArchives()
    {
        if (_config.SentPrescriptionRetentionDays == 0)
        {
            return;
        }

        DateTime cutoffUtc = DateTime.UtcNow.AddDays(-_config.SentPrescriptionRetentionDays);
        foreach (string archiveDirectory in SafeEnumerateDirectories(_config.SentRoot))
        {
            string pdfPath = Path.Combine(archiveDirectory, "prescription.pdf");
            if (!File.Exists(pdfPath))
            {
                continue;
            }

            DateTime archiveTimeUtc = GetArchiveCompletedTimeUtc(archiveDirectory);
            if (archiveTimeUtc > cutoffUtc)
            {
                continue;
            }

            try
            {
                File.Delete(pdfPath);
                _log("Deleted retained sent prescription PDF after " + _config.SentPrescriptionRetentionDays.ToString(System.Globalization.CultureInfo.InvariantCulture) + " day retention: " + Path.GetFileName(archiveDirectory));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log("Could not delete retained sent prescription PDF for " + Path.GetFileName(archiveDirectory) + ": " + ex.Message);
            }
        }
    }

    private static IEnumerable<string> SafeEnumerateDirectories(string root)
    {
        try
        {
            return Directory.Exists(root)
                ? Directory.EnumerateDirectories(root).ToArray()
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            return [];
        }
    }

    private static DateTime GetArchiveCompletedTimeUtc(string archiveDirectory)
    {
        string resultPath = Path.Combine(archiveDirectory, "result.json");
        try
        {
            if (File.Exists(resultPath))
            {
                using JsonDocument document = JsonDocument.Parse(File.ReadAllText(resultPath));
                if (document.RootElement.TryGetProperty("CompletedAtUtc", out JsonElement completedAt) &&
                    completedAt.TryGetDateTimeOffset(out DateTimeOffset parsed))
                {
                    return parsed.UtcDateTime;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
        }

        return Directory.GetLastWriteTimeUtc(archiveDirectory);
    }

    private static ProcessingResult CreateResult(string packageName, PackageOutcome outcome, string message)
    {
        return new ProcessingResult
        {
            PackageId = packageName,
            Outcome = outcome,
            CompletedAtUtc = DateTimeOffset.UtcNow,
            Message = message
        };
    }

    private static RequestAttachmentMetadata TryReadRequestMetadata(string packageDirectory)
    {
        try
        {
            string requestPath = Path.Combine(packageDirectory, "request.json");
            if (!File.Exists(requestPath))
            {
                return new RequestAttachmentMetadata();
            }

            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(requestPath));
            JsonElement root = document.RootElement;
            string documentKind = FirstNonEmpty(Read(root, "documentKind"), ReadNested(root, "pickerSelection", "documentKind"), "ClinicalDocument");
            string documentName = FirstNonEmpty(
                Read(root, "documentName"),
                ReadNested(root, "pickerSelection", "documentName"),
                string.Equals(documentKind, "Prescription", StringComparison.OrdinalIgnoreCase) ? "Prescription" : "Clinical document");
            string attachmentDisplayName = AttachmentDisplayName.Sanitize(
                FirstNonEmpty(Read(root, "attachmentDisplayName"), ReadNested(root, "pickerSelection", "attachmentDisplayName")),
                documentKind);
            return new RequestAttachmentMetadata(documentKind, documentName, attachmentDisplayName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new RequestAttachmentMetadata();
        }

        static string Read(JsonElement root, string name)
        {
            return root.TryGetProperty(name, out JsonElement value) ? value.ToString() : string.Empty;
        }

        static string ReadNested(JsonElement root, string parent, string child)
        {
            return root.TryGetProperty(parent, out JsonElement parentElement) && parentElement.ValueKind == JsonValueKind.Object
                ? Read(parentElement, child)
                : string.Empty;
        }

        static string FirstNonEmpty(params string[] values)
        {
            return values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty;
        }
    }

    private static ProcessingResult CreateResult(
        DeliveryPackage package,
        PackageOutcome outcome,
        string message,
        bool mailSent,
        bool chartCopied,
        string chartCopyPath = "")
    {
        return new ProcessingResult
        {
            PackageId = package.PackageId,
            Outcome = outcome,
            CompletedAtUtc = DateTimeOffset.UtcNow,
            Message = message,
            RecipientEmail = package.RecipientEmail,
            PdfSha256 = package.PdfSha256,
            CompletedPackageHash = package.CompletedPackageHash,
            DocumentKind = package.DocumentKind,
            DocumentName = package.DocumentName,
            InternalPackagePdf = Path.GetFileName(package.AttachmentPath),
            AttachmentDisplayName = package.AttachmentDisplayName,
            MailSent = mailSent,
            ChartCopied = chartCopied,
            ChartCopyPath = chartCopyPath
        };
    }

    private static void MoveToArchive(string sourceDirectory, string archiveRoot)
    {
        Directory.CreateDirectory(archiveRoot);
        string destination = Path.Combine(archiveRoot, Path.GetFileName(sourceDirectory));
        if (Directory.Exists(destination))
        {
            destination += "-" + Guid.NewGuid().ToString("N")[..8];
        }

        if (string.Equals(
            Path.GetPathRoot(Path.GetFullPath(sourceDirectory)),
            Path.GetPathRoot(Path.GetFullPath(destination)),
            StringComparison.OrdinalIgnoreCase))
        {
            Directory.Move(sourceDirectory, destination);
            return;
        }

        CopyDirectory(sourceDirectory, destination);
        Directory.Delete(sourceDirectory, recursive: true);
    }

    private static bool TryValidateRecipientForSendBoundary(string recipientEmail, IReadOnlyCollection<string> allowedDomains, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(recipientEmail))
        {
            error = "Recipient email rejected: address is blank.";
            return false;
        }

        System.Net.Mail.MailAddress address;
        try
        {
            address = new System.Net.Mail.MailAddress(recipientEmail);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        {
            error = "Recipient email rejected: address is malformed.";
            return false;
        }

        if (!string.Equals(address.Address, recipientEmail.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            error = "Recipient email rejected: address is malformed.";
            return false;
        }

        string domain = address.Host;
        if (!allowedDomains.Any(allowed => string.Equals(domain, allowed, StringComparison.OrdinalIgnoreCase)))
        {
            error = "Recipient email rejected: domain is not in the approved HealthMailer allow-list.";
            return false;
        }

        return true;
    }

    private static void CopyDirectory(string sourceDirectory, string destinationDirectory)
    {
        Directory.CreateDirectory(destinationDirectory);
        foreach (string directory in Directory.EnumerateDirectories(sourceDirectory, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(sourceDirectory, directory);
            Directory.CreateDirectory(Path.Combine(destinationDirectory, relative));
        }

        foreach (string file in Directory.EnumerateFiles(sourceDirectory, "*", SearchOption.AllDirectories))
        {
            if (string.Equals(Path.GetFileName(file), ".healthmailer.lock", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string relative = Path.GetRelativePath(sourceDirectory, file);
            string destination = Path.Combine(destinationDirectory, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination, overwrite: false);
        }
    }

    private sealed class PackageClaim : IDisposable
    {
        private readonly string _lockPath;
        private FileStream? _stream;

        public PackageClaim(string lockPath, FileStream stream)
        {
            _lockPath = lockPath;
            _stream = stream;
        }

        public void Release()
        {
            FileStream? stream = Interlocked.Exchange(ref _stream, null);
            stream?.Dispose();
            try
            {
                if (File.Exists(_lockPath))
                {
                    File.Delete(_lockPath);
                }
            }
            catch (IOException)
            {
            }
        }

        public void Dispose()
        {
            _stream?.Dispose();
        }
    }

    private sealed record RequestAttachmentMetadata(
        string DocumentKind = "",
        string DocumentName = "",
        string AttachmentDisplayName = "");
}

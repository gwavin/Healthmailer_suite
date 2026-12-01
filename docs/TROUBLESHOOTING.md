# Troubleshooting

## Watcher Not Running

```powershell
Get-ScheduledTask -TaskName HealthMailer
Get-ScheduledTaskInfo -TaskName HealthMailer
Get-Process -Name HealthMailer -ErrorAction SilentlyContinue
```

Start it:

```powershell
Start-ScheduledTask -TaskName HealthMailer
```

Reinstall task:

```powershell
& "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -File .\tools\Install-HealthMailerTask.ps1
```

## Packages Remain In Handoff Folder

Check for:

- missing `READY`
- existing `.healthmailer.lock` owned by an active HealthMailer PID, or malformed lock ownership left fail-closed
- malformed `request.json`
- PDF hash mismatch
- package already sent
- package still queued in printRxer local outbox because the share was unavailable

Inspect:

```powershell
Get-ChildItem C:\ProgramData\printRxer\handoff -Force
Get-Content C:\ProgramData\HealthMailer\logs\healthmailer.log -Tail 80
Get-ChildItem C:\ProgramData\printRxer\pending-outbox
Get-Content C:\ProgramData\printRxer\logs\printRxer.log -Tail 80
```

If HealthMailer logs that the handoff folder is unavailable, restore UNC/share access; the watcher should remain alive and retry by polling.

## Picker Does Not Open For A Captured Job

printRxer intentionally waits before opening the picker if the capture is not safe to process. Check:

- `metadata.json` exists.
- `job.xps` or `job.oxps` exists, is non-empty, and is no longer being written.
- `submittingUserSid` matches the current Windows user.
- The capture has not been moved to `C:\ProgramData\printRxer\deferred`.

Deferred captures include `printRxer_failure.txt` with outcomes such as `JobOwnerMismatch` or `PayloadNotReady`.

## Recipient List Is Missing Or Stale

The preferred recipient list is:

```text
<HandoffRoot>\recipients\recipients.csv
```

printRxer should still open the picker from local sources if the central share is slow or unavailable. Check:

```powershell
Get-ChildItem C:\ProgramData\printRxer\data\recipients -Force
Get-Content C:\ProgramData\printRxer\data\recipients\recipient-source-status.json
Get-Content C:\ProgramData\printRxer\logs\printRxer.log -Tail 80
```

Useful source files:

- `recipients.cache.csv`: last-known-good central list.
- `bundled-recipients.csv`: release-time fallback.
- `recipient-source-status.json`: current source, central path, validation status, and warning.

If the central file is invalid, printRxer rejects it and keeps using cache or bundled fallback. Fix the central CSV, then use `Refresh recipients` in the picker or restart printRxer.

The recipients CSV is address book/configuration data only. It must not contain patient names, MRNs, prescription details, or other patient-identifiable information.

## PrintRxer Package Queued Locally

If the user sees a local queue notification, the PDF package has been built but could not be copied to the HealthMailer handoff folder. Check:

- the configured `HandoffRoot`
- UNC reachability from the printRxer machine
- server-side ACLs
- `C:\ProgramData\printRxer\pending-outbox`

Do not delete pending packages unless support has confirmed they are no longer needed.

Relevant printRxer log outcomes:

- `PackageQueuedLocal`: package was created locally before publish.
- `PackagePublished`: package reached the configured handoff folder.
- `PackagePublishDeferred`: expected transient publish problem; the package remains queued.
- `PackagePublishFailed`: unexpected publish problem; the package remains queued for support/retry.

## Outlook Send Fails

Run:

```powershell
HealthMailer.exe --validate --config C:\ProgramData\HealthMailer\healthmailer.settings.json
```

Check:

- Outlook is installed.
- Outlook is signed in for the runtime user.
- The sender mailbox is locally approved.
- The HealthMailer scheduled task is running in the intended user session.

## Legacy Chart/ViewPoint Copy Outcome

Chart/ViewPoint copy is removed/deferred in the current release. If older evidence contains `ChartCopyFailed`, confirm whether mail was sent and preserve the evidence for review. Do not attempt to enable chart copy through current configuration.

## Duplicate Package

If `result.json` shows `Duplicate`, HealthMailer found the package ID or completed package hash in:

```text
C:\ProgramData\HealthMailer\processed-ledger.jsonl
```

Do not manually resend without governance approval.

Only one HealthMailer runtime should use a given `LocalRoot` and `processed-ledger.jsonl`. The ledger cache detects external file changes, but multiple active senders against one ledger are still an unsupported operating model.

The active duplicate cache loads valid timestamped sent records from the previous 30 days and retains legacy timestamp-less records fail-closed. Do not manually edit or truncate the physical ledger.

## Archive Cleanup

HealthMailer removes `prescription.pdf` from successful `sent` archives after the configured `SentPrescriptionRetentionDays` period. The installer default is 14 days, while audit files such as `result.json` and `summary.txt` remain.

HealthMailer does not automatically delete failed or quarantine archives. If evidence storage is growing, escalate to the local governance/support process. Do not delete failed or quarantined packages without explicit review.

If a cleanup command is added later, it should be explicit and plan-only by default.

## Logs

HealthMailer logs are capped and rotated. If `healthmailer.log` is short, also inspect:

```powershell
Get-ChildItem C:\ProgramData\HealthMailer\logs\healthmailer*.log
Get-ChildItem C:\ProgramData\printRxer\logs\printRxer*.log
```

Support bundles exclude PDF payloads by default, but they may still contain patient-identifiable information in package metadata, `result.json`, `summary.txt`, logs, failed/quarantine evidence, recipient details, MRNs/patient hints, package IDs, hashes, and audit metadata. Treat them as HSE-machine/admin-restricted audit-support evidence. Keep them on HSE-controlled machines or approved HSE storage, restrict access to administrators and approved support/audit personnel, and do not email or transfer them outside approved HSE support/governance channels.


# Security

PrintRxer Suite is local-first.

## Transport Boundary

The active runtime does not introduce:

- project-operated SMTP
- Microsoft Graph send
- backend relay
- external upload service
- embedded mail credentials

printRxer creates packages only. HealthMailer owns delivery and hands mail to the locally signed-in Outlook profile through COM automation.

This split directly addresses the original printRxer operational pain point where every printing workstation needed a usable Outlook posture. Shared carts, F3/web-only Office users, and Citrix-style printing workstations can now hand off to a separate approved HealthMailer machine.

## Package Controls

HealthMailer sends only packages that pass all checks:

- package folder is not a staging folder
- `READY` exists
- `request.json`, `prescription.pdf`, and `request.sha256` exist
- `prescription.pdf` starts with `%PDF-`
- actual PDF SHA256 matches `request.json`
- actual PDF SHA256 matches `request.sha256`
- selected recipient email is present
- duplicate-send ledger does not already contain the package ID or completed package hash

The `READY` marker prevents half-written packages from being processed. SHA256 validation prevents mismatched PDF/metadata packages. Chart/ViewPoint copy is removed/deferred in the current release.

## Print Capture Controls

printRxer does not process another user's captured job by default. If `submittingUserSid` is present in `metadata.json`, it must match the current Windows user SID before the picker opens. If the SID is missing, the capture is deferred by default unless an explicit import/test override is used.

printRxer also waits for the captured payload to be stable before opening the picker. The payload must exist, be non-empty, be old enough to satisfy the stability window, and be readable. This avoids picker prompts for partially written XPS/OXPS files.

The native port monitor is loaded by the Windows Print Spooler under `NT AUTHORITY\SYSTEM`. Installation fixes `PrintRxerPortMonitor.dll` directly under `%SystemRoot%\System32`, replaces its inherited DACL with explicit SYSTEM and Administrators full control plus read/execute for LocalService and the restricted Windows PrintSpoolerService SID, and restricts monitor-registry modification to SYSTEM and Administrators while permitting the spooler service read-only access. Installation fails if these ACL checks do not pass. Port-monitor and driver repair scripts require an elevated administrative PowerShell session.

## Audit Evidence

HealthMailer writes `result.json` for terminal outcomes and preserves packages in `sent`, `failed`, or `quarantine`.

Successful `sent` archives keep audit evidence, but `prescription.pdf` is removed after the configured `SentPrescriptionRetentionDays` period. The installer default is 14 days. Failed and quarantined packages require explicit review and must not be silently deleted by background processing.

This is audit evidence, not legal non-repudiation. Local governance still owns:

- approved sender mailbox
- Outlook profile policy
- Healthmail account approval
- workstation access policy
- shared-folder ACLs

## Duplicate Protection

`processed-ledger.jsonl` records sent package IDs and completed package hashes. If the same package ID or completed package hash is seen again, HealthMailer quarantines it rather than sending.

The ledger is treated as safety-critical duplicate-send evidence. HealthMailer reloads its in-memory ledger cache when the ledger file timestamp or length changes, and appends ledger records under an exclusive file lock. Operationally, one HealthMailer runtime should still own a given `LocalRoot` and ledger.

## Failure Handling

Validation failures and duplicates are quarantined. Mail failures are archived to `failed`. HealthMailer fails closed: malformed packages are not sendable work.

Failed and quarantined packages include `result.json` and `summary.txt` where a terminal HealthMailer outcome is reached. printRxer deferred captures include a readable `printRxer_failure.txt` reason.

## Log Retention

HealthMailer caps and rotates `healthmailer.log` using the `Logging` config. Defaults keep the active log plus five rotated logs at 10 MB each, limiting local log growth without adding PHI beyond existing operational metadata.

Support bundles and ProgramData archives are audit-support evidence and may contain patient-identifiable information even when PDF payload files are excluded. Package metadata, `result.json`, `summary.txt`, logs, failed/quarantine evidence, recipient details, MRNs/patient hints, package IDs, hashes, and audit metadata may be present. Keep this evidence on HSE-controlled machines or approved HSE storage, restrict access to administrators and approved support/audit personnel, and do not email or transfer it outside approved HSE support/governance channels. Standard uninstall preserves ProgramData evidence by default so audit/support evidence is not accidentally removed.

## Folder Access

Ordinary users should not browse, edit, or delete HealthMailer archives, logs, config, or ledger. Shared handoff folders should be configured by IT and restricted to the minimum required identities.

Local ACL hardening applies only to local NTFS folders. It does not secure remote UNC shares; UNC share and NTFS permissions must be configured on the file server by IT.

Local folder hardening is role-specific:

- local handoff/drop folder: SYSTEM and Administrators Full Control, runtime user Modify, Builtin Users Modify only for intentional same-machine drop compatibility
- HealthMailer local root, sent, failed, quarantine, logs, and ledger: SYSTEM and Administrators Full Control, runtime user Modify, no generic Builtin Users rule
- config file: SYSTEM and Administrators Full Control, runtime user Read/ReadAndExecute after install, no generic Builtin Users rule
- printRxer local outbox, published, failed, logs, temp, and config folders: restricted to SYSTEM, Administrators, and the runtime user; local handoff/drop is the only printRxer folder that may allow broader local write access

## Chart/ViewPoint Copy

Chart/ViewPoint copy is removed/deferred and cannot be enabled in the current release. Legacy audit fields and the `ChartCopyFailed` outcome remain readable for compatibility with older evidence.

## Known Limits

- For this release, HealthMailer application binaries remain at `C:\ProgramData\HealthMailer\app` rather than Program Files. The installer applies and verifies a protected application-binary ACL on that folder: SYSTEM and Administrators retain full control, the intended HealthMailer runtime user retains read/execute access, and broad ordinary groups must not have write/tamper rights. Installation and `HealthMailerSetup.exe --validate` fail if this boundary cannot be verified.

- Outlook ultimately controls onward mail transmission.
- Shared folder ACLs cannot be fully enforced by application code.
- PDF import workflows may have weaker original print-job identity metadata than native print capture.
- Any future ViewPoint/chart import workflow requires separate design, security review, and local validation before clinical use.


## Data Flow

The suite stays on the workstation and the IT-managed handoff share. There is no project SMTP, Graph, or telemetry endpoint.

```text
clinical app -> printRxer XPS printer
  -> PrintRxerPortMonitor.dll (spooler, NT AUTHORITY\SYSTEM)
  -> local ProgramData capture folder
  -> printRxer picker (interactive user)
  -> validated package on the handoff share (READY + request.json + PDF + hashes)
  -> HealthMailer watcher (approved sender user)
  -> local Outlook COM / Healthmail
  -> sent / failed / quarantine archives and logs
```

Packages are integrity-checked with SHA-256 of the PDF, but they are not cryptographically authenticated as coming from a printRxer installation. The handoff share ACL is the real authorisation boundary. See [HANDOFF-FOLDER-SETUP.md](docs/HANDOFF-FOLDER-SETUP.md) for the required permissions:

- printRxer writers: create and write package folders under the drop root
- HealthMailer watcher: read, lock, move, and delete under the drop root
- recipients folder: IT write only; printRxer identities read only
- ordinary clinical users: no browse or delete on the share unless a site explicitly approves it

## What Installation Changes

The installers may create or change:

- `C:\Program Files\printRxer` application files and a `printRxer` scheduled task for `BUILTIN\Users`
- `C:\ProgramData\printRxer` working, log, config, and local handoff folders
- `C:\ProgramData\HealthMailer\app` application files, `healthmailer.settings.json`, and a `HealthMailer` scheduled task for the intended sender user
- `PrintRxerPortMonitor.dll` under `%SystemRoot%\System32`, loaded by the Print Spooler as SYSTEM, with a restricted DACL
- the printRxer XPS print queue and a package-aware driver that depends on the inbox Microsoft XPS core driver
- optional import of an IT-provided Authenticode certificate into LocalMachine\TrustedPublisher only, when an administrator explicitly passes `-ImportSigningCertificate`; Root import is never the default and requires `-AllowTrustedRootImport`
- no default import of `CN=PrintRxer Driver Test`, and no exportable test-certificate generation during install

Uninstall removes the tasks, printer, port monitor, application files, and any certificate the installer recorded as imported (plus leftover PrintRxer test certificates). ProgramData evidence is preserved unless `--remove-data` is used.

## Signing, SBOM, and License

Release binaries and PowerShell scripts should be Authenticode-signed and timestamped with an IT- or publisher-provided certificate. See [CODE-SIGNING.md](docs/CODE-SIGNING.md) and `tools\Sign-PrintRxer.ps1`. Generate a CycloneDX SBOM with `tools\New-PrintRxerSbom.ps1` after publishing; this suite has no third-party NuGet dependencies, so the SBOM lists first-party components plus the shared .NET 10 Desktop Runtime. First-party code is licensed under the MIT License; see `LICENSE`.

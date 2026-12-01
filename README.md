# HealthMailer / printRxer Suite

This project contains the two workstation-side components for the printRxer workflow.

```text
printRxer printing machine
  print to local printRxer printer -> recipient picker -> validated handoff package

HealthMailer sending machine
  handoff watcher -> package validation -> local Outlook/Healthmail send -> archive evidence
```

`printRxer` creates validated handoff packages and does not send mail. `HealthMailer` watches the configured handoff folder, validates complete packages, sends through local Outlook/Healthmail, and archives the result.

## Preferred Deployment Note

Use [healthmailer_release_doc_cleaned.html](healthmailer_release_doc_cleaned.html) as the preferred external-facing release and deployment note for third-party installers, IT deployment teams, and governance reviewers.

The remaining Markdown files are internal/support/engineering references. They are useful for development, troubleshooting, and operations, but should not be presented as equally authoritative external deployment instructions.

## Components

- `apps/PrintRxerV3`: printRxer source path retained for compatibility; final user-facing product name is `printRxer`.
- `apps/HealthMailer`: handoff watcher, validation, Outlook/Healthmail send, and evidence archival.
- `native` and `assets/print-capture`: local Windows printer-capture layer.
- `installers/PrintRxerSuiteInstaller`: GUI-first suite launcher with live workstation posture badges, streaming validation, report export, support bundle creation, logs, and advanced repair/uninstall.
- `assets/recipients`: bundled recipient fallback data.
- `tests`: HealthMailer and printRxer contract/regression tests.

## Release Model

Generated release EXEs are framework-dependent Windows x64 applications targeting .NET 10 (current LTS). This is a deliberate choice so the shared .NET Desktop Runtime can be patched through Windows Update or IT's standard runtime deployment, instead of baking an unpatchable runtime into each EXE.

Target install machines need:

- the .NET 10 Desktop Runtime (not the SDK)
- 64-bit Windows

They should not need the .NET SDK, WDK, Visual Studio, or C++ build tools.

A development/build machine needs the .NET 10 SDK.

Create a release bundle from the project root:

```powershell
dotnet run --project .\tests\HealthMailer.Tests\HealthMailer.ContractTests.csproj
dotnet run --project .\apps\PrintRxerV3\tests\PrintRxerV3.ContractTests.csproj
& "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -File .\tools\New-PrintRxerSuiteReleaseBundle.ps1
```

The generated ZIPs are written under `dist\`. For normal installation, use `printRxerSuite-<version>.zip`, extract it, and run `PrintRxerSuiteInstaller.exe`.

`Validate installation` shows live progress and check details in the suite window (including scheduled tasks, printer capture queue readiness, HealthMailer live-send vs dry-run mode, classic Outlook COM registration, system free disk space, and port monitor ACLs), followed by a completion message. It checks local suite health; it does not send email or repair the installation. A stalled check stops after two minutes. Results remain in the window and can be copied in one click (`Copy output`) or exported to a timestamped diagnostic report (`Save report...`).

See [Signing HealthMailer releases](docs/CODE-SIGNING.md) and `tools\Sign-PrintRxer.ps1` for the IT signing arrangement and `-SignCertThumbprint` Authenticode signing stage in `New-PrintRxerSuiteReleaseBundle.ps1`. After publishing, generate a CycloneDX SBOM with `tools\New-PrintRxerSbom.ps1`. A license has not been chosen yet; see [LICENSE](LICENSE). Security, data flow, share permissions, and installer changes are documented in [SECURITY.md](SECURITY.md) and [HANDOFF-FOLDER-SETUP.md](docs/HANDOFF-FOLDER-SETUP.md).

Normal IT handoff starts with `PrintRxerSuiteInstaller.exe --smoke-test` from the extracted bundle folder. It validates the bundle layout without installing anything and writes `PrintRxerSuiteInstaller.smoke-test.log` beside the suite installer where possible. The full deterministic deployment flow is in [DEPLOYMENT.md](DEPLOYMENT.md).

## Short Enterprise Examples

Run commands from the extracted suite ZIP root when IT deployment tooling requires quiet mode.

```powershell
.\payload\setup\printRxerSetup.exe --quiet --handoff-root "\\server\HealthMailerDrop$\incoming"
.\payload\setup\printRxerSetup.exe --validate

.\payload\setup\HealthMailerSetup.exe --quiet --handoff-root "\\server\HealthMailerDrop$\incoming" --send-mail true --live-sending-approved true --sent-prescription-retention-days 14
.\payload\setup\HealthMailerSetup.exe --validate
```

Standard uninstall preserves local data/logs/archives by default:

```powershell
.\payload\setup\printRxerSetup.exe --uninstall --quiet
.\payload\setup\HealthMailerSetup.exe --uninstall --quiet
```

Clean lab reset is explicit:

```powershell
.\payload\setup\printRxerSetup.exe --uninstall --quiet --remove-data
.\payload\setup\HealthMailerSetup.exe --uninstall --quiet --remove-data
```

## Safety Notes

- `READY` prevents half-written package processing.
- SHA256 validation prevents mismatched PDF/metadata sends.
- The duplicate ledger records send history. HealthMailer checks valid timestamped sent records from the previous 30 days, plus legacy timestamp-less records, in its active duplicate cache.
- `result.json` and `summary.txt` provide terminal evidence for sent, failed, and quarantined packages.
- printRxer installation/removal may require administrator/UAC approval because printer capture includes a port monitor, XPS driver, and local `printRxer` printer queue.
- printRxer is installed once per machine. Its watcher scheduled task is registered for all interactive Windows users so shared workstations start a user-scoped watcher when each user logs on.
- HealthMailer must be installed and run as the intended Outlook/Healthmail sender Windows user; Outlook COM automation depends on that signed-in user profile.

## Licensing Status

This project is currently maintained as a development/prototype repository. No public open-source licence has yet been applied. Do not redistribute or reuse without explicit permission from the repository owner.

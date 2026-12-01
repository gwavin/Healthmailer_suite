# printRxer Uninstall

The default uninstall removes the scheduled watcher and leaves local package/capture evidence intact.

Preserved by default:

```text
C:\ProgramData\printRxer\handoff
C:\ProgramData\printRxer\processed
C:\ProgramData\printRxer\deferred
```

## Plan Only

```powershell
& "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -File .\tools\Uninstall-printRxer.ps1 -PlanOnly
```

## Standard Uninstall

```powershell
& "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -File .\tools\Uninstall-printRxer.ps1
```

This removes the `printRxer` scheduled task and stops running `printRxer.exe` processes.

## Remove Published Runtime

```powershell
& "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -File .\tools\Uninstall-printRxer.ps1 `
  -PublishedRuntime 'C:\Program Files\printRxer'
```

## Remove Local Data

Only use after confirming local handoff/capture data is no longer required:

```powershell
& "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -File .\tools\Uninstall-printRxer.ps1 -RemoveData
```

## Post-Uninstall Check

```powershell
& "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -File .\tools\Test-printRxerUninstallState.ps1
```


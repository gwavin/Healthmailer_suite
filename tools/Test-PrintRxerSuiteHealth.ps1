param(
    [string]$PrintRxerConfig = "C:\ProgramData\printRxer\config\printRxer.settings.json",
    [string]$HealthMailerConfig = "C:\ProgramData\HealthMailer\healthmailer.settings.json",
    [int]$PendingWarningMinutes = 10,
    [int]$ReadyWarningMinutes = 10,
    [int]$MinimumFreeDiskGb = 1,
    [switch]$Json,
    [switch]$PlanOnly
)

$ErrorActionPreference = 'Stop'

function Write-ValidationStep([string]$Message) {
    if (-not $Json) { Write-Host "Checking: $Message" }
}

function Get-DirectoryCount([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Container)) { return 0 }
    return @(Get-ChildItem -LiteralPath $Path -Directory -ErrorAction SilentlyContinue).Count
}

function Get-ReadyPackageCount([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Container)) { return 0 }
    return @(Get-ChildItem -LiteralPath $Path -Directory -ErrorAction SilentlyContinue | Where-Object {
        -not $_.Name.StartsWith('.') -and (Test-Path -LiteralPath (Join-Path $_.FullName 'READY'))
    }).Count
}

function Get-OldestAgeMinutes([string]$Path, [switch]$ReadyOnly) {
    if (-not (Test-Path -LiteralPath $Path -PathType Container)) { return $null }
    $items = Get-ChildItem -LiteralPath $Path -Directory -ErrorAction SilentlyContinue
    if ($ReadyOnly) {
        $items = $items | Where-Object {
            -not $_.Name.StartsWith('.') -and (Test-Path -LiteralPath (Join-Path $_.FullName 'READY'))
        }
    }
    $oldest = $items | Sort-Object CreationTimeUtc | Select-Object -First 1
    if ($null -eq $oldest) { return $null }
    return [math]::Round(((Get-Date).ToUniversalTime() - $oldest.CreationTimeUtc).TotalMinutes, 1)
}

function Get-TaskState([string]$Name) {
    try {
        return (Get-ScheduledTask -TaskName $Name -ErrorAction Stop).State.ToString()
    } catch {
        return 'NotInstalled'
    }
}

function Get-FreeDiskGb([string]$TargetPath) {
    try {
        $root = [System.IO.Path]::GetPathRoot([System.IO.Path]::GetFullPath($TargetPath))
        if ([string]::IsNullOrWhiteSpace($root)) { return $null }
        $drive = New-Object System.IO.DriveInfo($root)
        return [math]::Round($drive.AvailableFreeSpace / 1GB, 2)
    } catch {
        return $null
    }
}

function Test-PrintRxerCaptureComponents([string]$TaskState) {
    if ($TaskState -eq 'NotInstalled') {
        return 'NotInstalled'
    }

    try {
        $printer = Get-Printer -Name 'printRxer' -ErrorAction SilentlyContinue
        $port = Get-PrinterPort -Name 'printrx:' -ErrorAction SilentlyContinue
        $driver = Get-PrinterDriver -Name 'PrintRxer XPS Driver' -ErrorAction SilentlyContinue
        $missing = New-Object System.Collections.Generic.List[string]
        if ($null -eq $printer) { $missing.Add("printer queue 'printRxer'") }
        if ($null -eq $port) { $missing.Add("port 'printrx:'") }
        if ($null -eq $driver) { $missing.Add("driver 'PrintRxer XPS Driver'") }
        if ($missing.Count -gt 0) {
            $critical.Add("printRxer capture components missing: $($missing -join ', ').")
            return 'Incomplete'
        }
        return 'Ready'
    } catch {
        $notices.Add("Notice: Could not query local print spooler objects: $($_.Exception.Message)")
        return 'Unknown'
    }
}

function Test-OutlookComRegistration {
    $regKeyPath = "Registry::HKEY_CLASSES_ROOT\CLSID\{0006F03A-0000-0000-C000-000000000046}\LocalServer32"
    try {
        if (-not (Test-Path -LiteralPath $regKeyPath)) {
            return @{ Valid = $false; Detail = 'Classic Outlook COM LocalServer32 key not found.' }
        }
        $rawCommand = (Get-ItemProperty -LiteralPath $regKeyPath -ErrorAction Stop).'(default)'
        if ([string]::IsNullOrWhiteSpace($rawCommand)) {
            return @{ Valid = $false; Detail = 'Classic Outlook COM LocalServer32 default value is empty.' }
        }
        $trimmed = $rawCommand.Trim()
        $exePath = $null
        if ($trimmed.StartsWith('"')) {
            $endQuote = $trimmed.IndexOf('"', 1)
            if ($endQuote -gt 1) { $exePath = $trimmed.Substring(1, $endQuote - 1) }
        }
        if ([string]::IsNullOrWhiteSpace($exePath)) {
            $exeIdx = $trimmed.IndexOf('.exe', [System.StringComparison]::OrdinalIgnoreCase)
            $exePath = if ($exeIdx -gt 0) { $trimmed.Substring(0, $exeIdx + 4) } else { ($trimmed -split '\s+')[0] }
        }
        $expanded = [Environment]::ExpandEnvironmentVariables($exePath)
        if (-not (Test-Path -LiteralPath $expanded -PathType Leaf)) {
            return @{ Valid = $false; Detail = "Outlook executable not found at '$expanded'." }
        }
        return @{ Valid = $true; Detail = $expanded }
    } catch {
        return @{ Valid = $false; Detail = "Failed to inspect Outlook COM registration: $($_.Exception.Message)" }
    }
}

function Test-PrintRxerPortMonitorSecurity {
    $dllPath = Join-Path $env:WINDIR 'System32\PrintRxerPortMonitor.dll'
    $regPath = "Registry::HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Print\Monitors\PrintRxer Port Monitor"
    
    if (Test-Path -LiteralPath $dllPath) {
        try {
            $acl = Get-Acl -LiteralPath $dllPath
            foreach ($rule in $acl.Access) {
                if ($rule.AccessControlType -eq 'Allow') {
                    $sid = $null
                    try {
                        $sid = $rule.IdentityReference.Translate([System.Security.Principal.SecurityIdentifier]).Value
                    } catch {
                        $sid = $rule.IdentityReference.Value
                    }
                    if ($sid -ne 'S-1-5-18' -and $sid -ne 'S-1-5-32-544') {
                        $rights = $rule.FileSystemRights
                        # Check for specific write/modify rights to avoid false positives with ReadAndExecute/Read
                        $writeModifyFlags = [System.Security.AccessControl.FileSystemRights]::WriteData -bor
                                            [System.Security.AccessControl.FileSystemRights]::AppendData -bor
                                            [System.Security.AccessControl.FileSystemRights]::WriteAttributes -bor
                                            [System.Security.AccessControl.FileSystemRights]::WriteExtendedAttributes -bor
                                            [System.Security.AccessControl.FileSystemRights]::Delete -bor
                                            [System.Security.AccessControl.FileSystemRights]::ChangePermissions -bor
                                            [System.Security.AccessControl.FileSystemRights]::TakeOwnership
                        if (($rights -band $writeModifyFlags) -ne 0) {
                            $critical.Add("CRITICAL_SECURITY_FAILURE: DLL '$dllPath' allows write/modify access to non-admin identity '$($rule.IdentityReference.Value)' ($sid).")
                        }
                    }
                }
            }
        }
        catch {
            $ex = $_.Exception
            $isUnauthorized = $false
            if ($null -ne $ex) {
                if ($ex -is [System.UnauthorizedAccessException] -or $ex -is [System.Security.SecurityException]) {
                    $isUnauthorized = $true
                } elseif ($null -ne $ex.InnerException -and ($ex.InnerException -is [System.UnauthorizedAccessException] -or $ex.InnerException -is [System.Security.SecurityException])) {
                    $isUnauthorized = $true
                }
            }
            if (-not $isUnauthorized -and $_.ToString() -match "unauthorized|permission|access") {
                $isUnauthorized = $true
            }

            if ($isUnauthorized) {
                $notices.Add("Notice: Skipping DLL ACL validation because the current user does not have permission to read ACLs (expected for standard users).")
            } else {
                $critical.Add("CRITICAL_SECURITY_FAILURE: Failed to query/verify ACL for DLL '$dllPath': $_")
            }
        }
    }

    if (Test-Path -Path $regPath) {
        try {
            $acl = Get-Acl -Path $regPath
            foreach ($rule in $acl.Access) {
                if ($rule.AccessControlType -eq 'Allow') {
                    $sid = $null
                    try {
                        $sid = $rule.IdentityReference.Translate([System.Security.Principal.SecurityIdentifier]).Value
                    } catch {
                        $sid = $rule.IdentityReference.Value
                    }
                    if ($sid -ne 'S-1-5-18' -and $sid -ne 'S-1-5-32-544') {
                        $rights = $rule.RegistryRights
                        # Check for specific write/modify rights to avoid false positives with ReadKey
                        $writeModifyFlags = [System.Security.AccessControl.RegistryRights]::SetValue -bor
                                            [System.Security.AccessControl.RegistryRights]::CreateSubKey -bor
                                            [System.Security.AccessControl.RegistryRights]::CreateLink -bor
                                            [System.Security.AccessControl.RegistryRights]::Delete -bor
                                            [System.Security.AccessControl.RegistryRights]::ChangePermissions -bor
                                            [System.Security.AccessControl.RegistryRights]::TakeOwnership
                        if (($rights -band $writeModifyFlags) -ne 0) {
                            $critical.Add("CRITICAL_SECURITY_FAILURE: Registry key '$regPath' allows write/modify access to non-admin identity '$($rule.IdentityReference.Value)' ($sid).")
                        }
                    }
                }
            }
        }
        catch {
            $ex = $_.Exception
            $isUnauthorized = $false
            if ($null -ne $ex) {
                if ($ex -is [System.UnauthorizedAccessException] -or $ex -is [System.Security.SecurityException]) {
                    $isUnauthorized = $true
                } elseif ($null -ne $ex.InnerException -and ($ex.InnerException -is [System.UnauthorizedAccessException] -or $ex.InnerException -is [System.Security.SecurityException])) {
                    $isUnauthorized = $true
                }
            }
            if (-not $isUnauthorized -and $_.ToString() -match "unauthorized|permission|access") {
                $isUnauthorized = $true
            }

            if ($isUnauthorized) {
                $notices.Add("Notice: Skipping registry ACL validation because the current user does not have permission to read ACLs (expected for standard users).")
            } else {
                $critical.Add("CRITICAL_SECURITY_FAILURE: Failed to query/verify ACL for registry key '$regPath': $_")
            }
        }
    }
}

$warnings = New-Object System.Collections.Generic.List[string]
$critical = New-Object System.Collections.Generic.List[string]
$notices = New-Object System.Collections.Generic.List[string]

$printConfig = $null
$healthConfig = $null
Write-ValidationStep 'scheduled tasks and local configuration'
$printTaskState = Get-TaskState 'printRxer'
$healthTaskState = Get-TaskState 'HealthMailer'
$printProgramData = "C:\ProgramData\printRxer"
$printProgramDataExists = Test-Path -LiteralPath $printProgramData -PathType Container
if ($printProgramDataExists) {
    # Folder exists
} else {
    if ($printTaskState -eq 'NotInstalled') {
        $notices.Add("printRxer ProgramData folder not found: $printProgramData")
    } else {
        $critical.Add("printRxer ProgramData folder not found: $printProgramData")
    }
}

if (Test-Path -LiteralPath $PrintRxerConfig) {
    $printConfig = Get-Content -LiteralPath $PrintRxerConfig | ConvertFrom-Json
} else {
    if ($printTaskState -eq 'NotInstalled') {
        $notices.Add("printRxer is not installed; config not found: $PrintRxerConfig")
    } else {
        $critical.Add("printRxer config not found: $PrintRxerConfig")
    }
}

$healthProgramData = "C:\ProgramData\HealthMailer"
$healthProgramDataExists = Test-Path -LiteralPath $healthProgramData -PathType Container
if ($healthProgramDataExists) {
    # Folder exists
} else {
    if ($healthTaskState -eq 'NotInstalled') {
        $notices.Add("HealthMailer ProgramData folder not found: $healthProgramData")
    } else {
        $critical.Add("HealthMailer ProgramData folder not found: $healthProgramData")
    }
}

if (Test-Path -LiteralPath $HealthMailerConfig) {
    $healthConfig = Get-Content -LiteralPath $HealthMailerConfig | ConvertFrom-Json
} else {
    if ($healthTaskState -eq 'NotInstalled') {
        $notices.Add("HealthMailer is not installed; config not found: $HealthMailerConfig")
    } else {
        $critical.Add("HealthMailer config not found: $HealthMailerConfig")
    }
}

if ($printTaskState -eq 'NotInstalled' -and $healthTaskState -eq 'NotInstalled') {
    $notices.Add("No printRxer or HealthMailer scheduled tasks are installed. Preserved local data may remain after standard uninstall.")
}

Write-ValidationStep 'system disk capacity'
$freeDiskGb = Get-FreeDiskGb "C:\ProgramData"
if ($null -ne $freeDiskGb -and $MinimumFreeDiskGb -gt 0 -and $freeDiskGb -lt $MinimumFreeDiskGb) {
    $warnings.Add("System drive free disk space is $freeDiskGb GB (below minimum threshold of $MinimumFreeDiskGb GB).")
}

$printCaptureState = 'NotInstalled'
if ($printTaskState -ne 'NotInstalled') {
    Write-ValidationStep 'printRxer local printer queue, port and XPS driver'
    $printCaptureState = Test-PrintRxerCaptureComponents -TaskState $printTaskState
}

$printPendingCount = 0
$printPendingAge = $null
$healthReadyCount = 0
$healthReadyAge = $null
$failedCount = 0
$quarantineCount = 0
$healthSendMode = 'NotInstalled'
$outlookComState = 'Skipped'

if ($printConfig) {
    Write-ValidationStep 'printRxer pending packages and handoff folder'
    $printPendingCount = Get-DirectoryCount $printConfig.LocalOutboxRoot
    $printPendingAge = Get-OldestAgeMinutes $printConfig.LocalOutboxRoot
    if ($printPendingAge -ne $null -and $printPendingAge -ge $PendingWarningMinutes) {
        $warnings.Add("printRxer pending package age is $printPendingAge minutes.")
    }
    if (-not (Test-Path -LiteralPath $printConfig.HandoffRoot -PathType Container)) {
        $warnings.Add("printRxer handoff folder is unavailable: $($printConfig.HandoffRoot)")
    }
}

if ($healthConfig) {
    Write-ValidationStep 'HealthMailer ready packages, archives, mode and handoff folder'
    $healthReadyCount = Get-ReadyPackageCount $healthConfig.HandoffRoot
    $healthReadyAge = Get-OldestAgeMinutes $healthConfig.HandoffRoot -ReadyOnly
    $localRoot = $healthConfig.LocalRoot
    $failedCount = Get-DirectoryCount (Join-Path $localRoot 'failed')
    $quarantineCount = Get-DirectoryCount (Join-Path $localRoot 'quarantine')
    if ($healthReadyAge -ne $null -and $healthReadyAge -ge $ReadyWarningMinutes) {
        $warnings.Add("HealthMailer READY package age is $healthReadyAge minutes.")
    }
    if ($failedCount -gt 0) { $warnings.Add("HealthMailer failed package count is $failedCount.") }
    if ($quarantineCount -gt 0) { $warnings.Add("HealthMailer quarantine package count is $quarantineCount.") }
    if (-not (Test-Path -LiteralPath $healthConfig.HandoffRoot -PathType Container)) {
        $warnings.Add("HealthMailer handoff folder is unavailable: $($healthConfig.HandoffRoot)")
    }

    if ([bool]$healthConfig.SendMail) {
        $healthSendMode = 'LiveSend'
        if (-not ([bool]$healthConfig.ConfigCreatedByInstaller -and [bool]$healthConfig.LiveSendingApproved)) {
            $critical.Add("HealthMailer SendMail is enabled without installer-created live-sending approval flags.")
        }
        $outlookCheck = Test-OutlookComRegistration
        if ($outlookCheck.Valid) {
            $outlookComState = 'Valid'
        } else {
            $outlookComState = 'Invalid'
            $critical.Add("HealthMailer live sending requires classic Outlook COM: $($outlookCheck.Detail)")
        }
    } else {
        $healthSendMode = 'DryRunNoSend'
        $outlookComState = 'NotRequiredForDryRun'
    }
}

Write-ValidationStep 'printer port monitor permissions'
Test-PrintRxerPortMonitorSecurity

$result = [ordered]@{
    Status = if ($critical.Count -gt 0) { 'Critical' } elseif ($warnings.Count -gt 0) { 'Warning' } elseif ($printTaskState -eq 'NotInstalled' -and $healthTaskState -eq 'NotInstalled') { 'NotInstalled' } else { 'Healthy' }
    PrintRxerProgramDataExists = $printProgramDataExists
    HealthMailerProgramDataExists = $healthProgramDataExists
    PrintRxerConfig = $PrintRxerConfig
    HealthMailerConfig = $HealthMailerConfig
    PrintRxerTask = $printTaskState
    PrintRxerCaptureQueue = $printCaptureState
    HealthMailerTask = $healthTaskState
    HealthMailerMode = $healthSendMode
    OutlookComState = $outlookComState
    SystemFreeDiskGb = $freeDiskGb
    PrintRxerPendingCount = $printPendingCount
    PrintRxerOldestPendingAgeMinutes = $printPendingAge
    HealthMailerReadyCount = $healthReadyCount
    HealthMailerOldestReadyAgeMinutes = $healthReadyAge
    HealthMailerFailedCount = $failedCount
    HealthMailerQuarantineCount = $quarantineCount
    Notices = @($notices)
    Warnings = @($warnings)
    Critical = @($critical)
    PlanOnly = [bool]$PlanOnly
}

if ($Json) {
    $result | ConvertTo-Json -Depth 5
} else {
    Write-Host "PrintRxer Suite health: $($result.Status)"
    Write-Host "printRxer ProgramData: $(if ($result.PrintRxerProgramDataExists) { 'Exists' } else { 'Missing' })"
    Write-Host "HealthMailer ProgramData: $(if ($result.HealthMailerProgramDataExists) { 'Exists' } else { 'Missing' })"
    Write-Host "printRxer task / capture queue: $($result.PrintRxerTask) / $($result.PrintRxerCaptureQueue)"
    Write-Host "HealthMailer task / mode / Outlook COM: $($result.HealthMailerTask) / $($result.HealthMailerMode) / $($result.OutlookComState)"
    if ($null -ne $result.SystemFreeDiskGb) {
        Write-Host "System free disk space: $($result.SystemFreeDiskGb) GB"
    }
    Write-Host "Pending/READY/failed/quarantine: $printPendingCount/$healthReadyCount/$failedCount/$quarantineCount"
    foreach ($item in $notices) { Write-Host "NOTICE: $item" }
    foreach ($item in $warnings) { Write-Warning $item }
    foreach ($item in $critical) { Write-Error $item -ErrorAction Continue }
}

if ($critical.Count -gt 0) { exit 2 }
if ($warnings.Count -gt 0) { exit 1 }
exit 0

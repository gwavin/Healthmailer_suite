#Requires -RunAsAdministrator

[CmdletBinding()]
param(
    [switch]$CreateQueue = $true,
    [switch]$SetAsDefault,
    [string]$OptionsPath,
    [switch]$UsePrebuiltPackage,
    [string]$ImportSigningCertificate,
    [string]$SigningCertificateThumbprint,
    [switch]$AllowTrustedRootImport,
    [switch]$AllowTestCertificate
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$powershellExe = Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
$rundll32Exe = Join-Path $env:WINDIR 'System32\rundll32.exe'

$repoRoot = Split-Path -Parent $PSScriptRoot
$logDirectory = Join-Path $repoRoot 'bin\logs'
$logPath = Join-Path $logDirectory 'Install-PrintRxerDriver.log'
$portMonitorDllPath = Join-Path $env:WINDIR 'System32\PrintRxerPortMonitor.dll'
$spoolerServiceAccount = 'RESTRICTED SERVICES\PrintSpoolerService'

function Set-HardenedPortMonitorFileAcl {
    param([Parameter(Mandatory = $true)][string]$Path)

    $acl = Get-Acl -LiteralPath $Path
    $acl.SetAccessRuleProtection($true, $false)
    foreach ($rule in @($acl.Access)) {
        $acl.RemoveAccessRuleAll($rule)
    }
    $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new('SYSTEM', 'FullControl', 'Allow'))
    $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new('BUILTIN\Administrators', 'FullControl', 'Allow'))
    $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new('NT AUTHORITY\LOCAL SERVICE', 'ReadAndExecute,Read', 'Allow'))
    $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($spoolerServiceAccount, 'ReadAndExecute,Read', 'Allow'))
    Set-Acl -LiteralPath $Path -AclObject $acl
}

function Assert-HardenedPortMonitorFileAcl {
    param([Parameter(Mandatory = $true)][string]$Path)

    if (-not (Test-Path -LiteralPath $Path)) {
        throw "The SYSTEM-loaded port monitor DLL is missing: $Path"
    }
    $expected = @{
        'S-1-5-18' = [Security.AccessControl.FileSystemRights]::FullControl
        'S-1-5-32-544' = [Security.AccessControl.FileSystemRights]::FullControl
        'S-1-5-19' = [Security.AccessControl.FileSystemRights]::ReadAndExecute -bor [Security.AccessControl.FileSystemRights]::Read
    }
    $spoolerSid = ([Security.Principal.NTAccount]$spoolerServiceAccount).Translate([Security.Principal.SecurityIdentifier]).Value
    $expected[$spoolerSid] = [Security.AccessControl.FileSystemRights]::ReadAndExecute -bor [Security.AccessControl.FileSystemRights]::Read
    $acl = Get-Acl -LiteralPath $Path
    if (-not $acl.AreAccessRulesProtected) {
        throw "Port monitor DLL ACL inheritance is enabled: $Path"
    }
    $rules = @($acl.Access | Where-Object { -not $_.IsInherited })
    if ($rules.Count -ne $expected.Count) {
        throw "Port monitor DLL has unexpected explicit ACL entries: $Path"
    }
    foreach ($rule in $rules) {
        $sid = $rule.IdentityReference.Translate([Security.Principal.SecurityIdentifier]).Value
        if (-not $expected.ContainsKey($sid) -or $rule.AccessControlType -ne 'Allow' -or (($rule.FileSystemRights -band $expected[$sid]) -ne $expected[$sid])) {
            throw "Port monitor DLL ACL does not match the hardened specification: $Path"
        }
    }
}

function Import-RelaunchOptions {
    param(
        [string]$Path
    )

    if ([string]::IsNullOrWhiteSpace($Path)) {
        return
    }

    if (-not (Test-Path -LiteralPath $Path)) {
        throw "Relaunch options file not found: $Path"
    }

    try {
        $options = Import-Clixml -LiteralPath $Path
    } finally {
        Remove-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
    }

    if ($null -eq $options) {
        return
    }

    $script:CreateQueue = [bool]$options.CreateQueue
    $script:SetAsDefault = [bool]$options.SetAsDefault
    $script:UsePrebuiltPackage = [bool]$options.UsePrebuiltPackage
    $script:ImportSigningCertificate = [string]$options.ImportSigningCertificate
    $script:SigningCertificateThumbprint = [string]$options.SigningCertificateThumbprint
    $script:AllowTrustedRootImport = [bool]$options.AllowTrustedRootImport
    $script:AllowTestCertificate = [bool]$options.AllowTestCertificate
}

function New-RelaunchOptionsFile {
    param(
        [hashtable]$Options
    )

    $path = New-TemporaryFile
    [pscustomobject]$Options | Export-Clixml -LiteralPath $path
    return $path
}

Import-RelaunchOptions -Path $OptionsPath

if (-not ([Security.Principal.WindowsPrincipal] [Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    $relaunchOptionsPath = New-RelaunchOptionsFile @{
        CreateQueue = [bool]$CreateQueue
        SetAsDefault = [bool]$SetAsDefault
        UsePrebuiltPackage = [bool]$UsePrebuiltPackage
        ImportSigningCertificate = $ImportSigningCertificate
        SigningCertificateThumbprint = $SigningCertificateThumbprint
        AllowTrustedRootImport = [bool]$AllowTrustedRootImport
        AllowTestCertificate = [bool]$AllowTestCertificate
    }

    $elevatedProcess = Start-Process -FilePath $powershellExe -Verb RunAs -ArgumentList @('-NoProfile', '-File', $PSCommandPath, '-OptionsPath', $relaunchOptionsPath) -PassThru -Wait
    if ($null -eq $elevatedProcess) {
        throw 'Failed to launch elevated driver install process.'
    }
    if ($elevatedProcess.ExitCode -ne 0) {
        throw "Elevated driver install failed with exit code $($elevatedProcess.ExitCode)."
    }

    Write-Host 'Elevated driver install completed successfully.'
    exit 0
}

$buildScript = Join-Path $PSScriptRoot 'Build-PrintRxerDriverPackage.ps1'
$queueScript = Join-Path $PSScriptRoot 'Install-PrintRxerQueue.ps1'
$packageRoot = Join-Path $repoRoot 'assets\print-capture\driver-package\PrintRxer XPS Driver'
$infPath = Join-Path $packageRoot 'PrintRxerXpsDrv.inf'
$catalogPath = Join-Path $packageRoot 'printrxerxpsdrv.cat'
$certificateHelper = Join-Path $PSScriptRoot 'PrintRxerSigningCertificates.ps1'
$driverName = 'PrintRxer XPS Driver'
$environment = 'Windows x64'
$UPDP_SILENT_UPLOAD = 0x00000001
$UPDP_UPLOAD_ALWAYS = 0x00000002
$IPDFP_COPY_ALL_FILES = 0x00000001

New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null
Start-Transcript -Path $logPath -Force | Out-Null

function Write-Step {
    param([string]$Message)
    Write-Host "[PrintRxer.Driver] $Message"
}

function Format-HResult {
    param([int]$Value)
    return ('0x{0:X8}' -f ($Value -band 0xFFFFFFFFL))
}

function Get-FirstExistingToolPath {
    param(
        [string[]]$Patterns
    )

    foreach ($pattern in $Patterns) {
        $match = Get-ChildItem $pattern -File -ErrorAction SilentlyContinue |
            Sort-Object FullName -Descending |
            Select-Object -First 1 -ExpandProperty FullName
        if (-not [string]::IsNullOrWhiteSpace($match)) {
            return $match
        }
    }

    return $null
}


function Assert-DriverCatalogTrust {
    param(
        [Parameter(Mandatory = $true)][string]$CatalogPath
    )

    if (-not [string]::IsNullOrWhiteSpace($ImportSigningCertificate)) {
        . $certificateHelper
        $null = Import-PrintRxerSigningCertificate `
            -CertificatePath $ImportSigningCertificate `
            -ExpectedThumbprint $SigningCertificateThumbprint `
            -AllowTrustedRootImport:$AllowTrustedRootImport `
            -AllowTestCertificate:$AllowTestCertificate
    }

    $signature = Get-AuthenticodeSignature -LiteralPath $CatalogPath
    if ($signature.Status -ne 'Valid') {
        throw @"
The PrintRxer XPS driver catalog is not trusted on this computer (status: $($signature.Status)).
The installer no longer imports a test certificate into Trusted Root or Trusted Publishers.

IT must either:
  1. Deploy a hospital CA or Microsoft attestation trust with existing endpoint policy, then install the catalog signed by that publisher, or
  2. Pass -ImportSigningCertificate <path> (Trusted Publisher only) with an IT-provided leaf certificate. Use -AllowTrustedRootImport only when IT has explicitly approved importing a PrintRxer-specific cert into the machine root store. Do not use this for a shared hospital root CA; deploy those with GPO or Intune instead.

See docs/CODE-SIGNING.md.
"@
    }

    $signerThumbprint = $signature.SignerCertificate.Thumbprint
    if (-not [string]::IsNullOrWhiteSpace($SigningCertificateThumbprint)) {
        $expected = ($SigningCertificateThumbprint -replace '\s+', '').ToUpperInvariant()
        if ($signerThumbprint.ToUpperInvariant() -ne $expected) {
            throw "The driver catalog is signed by thumbprint $signerThumbprint, which does not match the requested thumbprint $expected."
        }
    }

    if ($signature.SignerCertificate.Subject -eq 'CN=PrintRxer Driver Test' -and -not $AllowTestCertificate) {
        throw "The driver catalog is signed with the PrintRxer test certificate. Production installs must use a hospital CA or attestation-signed catalog. Lab use requires -AllowTestCertificate."
    }

    Write-Step "Driver catalog signature is valid. Signer: $($signature.SignerCertificate.Subject) ($signerThumbprint)."
    return $signature
}

function Test-PrebuiltDriverPackageAvailable {
    return (
        (Test-Path -LiteralPath $infPath) -and
        (Test-Path -LiteralPath $catalogPath) -and
        (Test-Path -LiteralPath (Join-Path $packageRoot 'amd64\PrintRxerXpsDrv.gpd')) -and
        (Test-Path -LiteralPath (Join-Path $packageRoot 'amd64\PrintRxer-pipelineconfig.xml')) -and
        (Test-Path -LiteralPath (Join-Path $packageRoot 'amd64\PrintConfig.dll'))
    )
}

function Test-DriverBuildPrerequisitesAvailable {
    $gpdCheck = Get-FirstExistingToolPath -Patterns @(
        'C:\Program Files (x86)\Windows Kits\10\Tools\*\x64\gpdcheck.exe',
        'C:\Program Files\Windows Kits\10\Tools\*\x64\gpdcheck.exe'
    )
    $inf2Cat = Get-FirstExistingToolPath -Patterns @(
        'C:\Program Files (x86)\Windows Kits\10\bin\*\x86\Inf2Cat.exe',
        'C:\Program Files (x86)\Windows Kits\10\bin\*\x64\Inf2Cat.exe',
        'C:\Program Files\Windows Kits\10\bin\*\x86\Inf2Cat.exe',
        'C:\Program Files\Windows Kits\10\bin\*\x64\Inf2Cat.exe'
    )
    $signtool = Get-FirstExistingToolPath -Patterns @(
        'C:\Program Files (x86)\Windows Kits\10\bin\*\x64\signtool.exe',
        'C:\Program Files\Windows Kits\10\bin\*\x64\signtool.exe'
    )
    $printConfigDll = 'C:\Windows\System32\spool\drivers\x64\3\PrintConfig.dll'

    return (
        (-not [string]::IsNullOrWhiteSpace($gpdCheck)) -and
        (-not [string]::IsNullOrWhiteSpace($inf2Cat)) -and
        (-not [string]::IsNullOrWhiteSpace($signtool)) -and
        (Test-Path -LiteralPath $printConfigDll)
    )
}

try {
    Set-HardenedPortMonitorFileAcl -Path $portMonitorDllPath
    Assert-HardenedPortMonitorFileAcl -Path $portMonitorDllPath

    if (-not $UsePrebuiltPackage -and -not (Test-DriverBuildPrerequisitesAvailable)) {
        if (Test-PrebuiltDriverPackageAvailable) {
            Write-Step 'Local Windows driver build tools were not found. Falling back to the prebuilt signed driver package.'
            $UsePrebuiltPackage = $true
        } else {
            throw 'The local Windows driver build tools were not found, and no prebuilt signed driver package is available. Use a prebuilt install bundle or rerun Install-PrintRxer.ps1 -UsePrebuiltArtifacts.'
        }
    }

    if ($UsePrebuiltPackage) {
        Write-Step 'Using prebuilt driver package.'
        if (-not (Test-Path -LiteralPath $infPath)) {
            throw "Prebuilt driver INF not found: $infPath"
        }
        if (-not (Test-Path -LiteralPath $catalogPath)) {
            throw "Prebuilt driver catalog not found: $catalogPath"
        }

        $signature = Assert-DriverCatalogTrust -CatalogPath $catalogPath
    } else {
        Write-Step 'Building driver package scaffold and catalog.'
        if (-not (Test-Path -LiteralPath $buildScript)) {
            throw "Driver package build script was not found: $buildScript. Stage the package with tools/Build-PrintRxerDriverPackage.ps1 or install a prebuilt, IT-signed catalog with -UsePrebuiltPackage."
        }
        & $buildScript -GenerateCatalog

        $signtool = Get-FirstExistingToolPath -Patterns @(
            'C:\Program Files (x86)\Windows Kits\10\bin\*\x64\signtool.exe',
            'C:\Program Files\Windows Kits\10\bin\*\x64\signtool.exe'
        )

        if (-not $signtool) {
            throw 'Could not locate signtool.exe in the Windows Kits bin directory.'
        }

        $normalizedThumbprint = ($SigningCertificateThumbprint -replace '\s+', '').ToUpperInvariant()
        if ([string]::IsNullOrWhiteSpace($normalizedThumbprint)) {
            throw "Building a driver catalog requires -SigningCertificateThumbprint for an IT-provided or lab code-signing certificate already present in LocalMachine\My or CurrentUser\My. The installer no longer creates or trusts a self-signed test certificate. For a local lab certificate only, see tools/New-PrintRxerDriverTestCertificate.ps1."
        }

        $certificate = Get-ChildItem Cert:\LocalMachine\My, Cert:\CurrentUser\My -ErrorAction SilentlyContinue |
            Where-Object { $_.Thumbprint -eq $normalizedThumbprint } |
            Select-Object -First 1
        if (-not $certificate) {
            throw "Code-signing certificate with thumbprint $normalizedThumbprint was not found in LocalMachine\My or CurrentUser\My."
        }

        Write-Step "Signing generated catalog with '$($certificate.Subject)' ($normalizedThumbprint)."
        & $signtool sign /v /fd SHA256 /sha1 $certificate.Thumbprint /sm /s My $catalogPath
        if ($LASTEXITCODE -ne 0) {
            throw 'signtool failed while signing the PrintRxer driver catalog.'
        }

        $signature = Assert-DriverCatalogTrust -CatalogPath $catalogPath
    }

    if (-not ('PrintRxerDriverApi' -as [type])) {
        Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class PrintRxerDriverApi
{
    [DllImport("winspool.drv", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "UploadPrinterDriverPackageW")]
    public static extern int UploadPrinterDriverPackage(
        string pszServer,
        string pszInfPath,
        string pszEnvironment,
        uint dwFlags,
        IntPtr hwnd,
        StringBuilder pszDestInfPath,
        ref uint pcchDestInfPath);

    [DllImport("winspool.drv", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "InstallPrinterDriverFromPackageW")]
    public static extern int InstallPrinterDriverFromPackage(
        string pszServer,
        string pszInfPath,
        string pszDriverName,
        string pszEnvironment,
        uint dwFlags);
}
"@
    }

    $destInfPathBuffer = New-Object System.Text.StringBuilder 1024
    [uint32]$destInfPathLength = [uint32]$destInfPathBuffer.Capacity

    Write-Step 'Uploading signed package into the print server driver store.'
    $uploadFlags = [uint32]($UPDP_SILENT_UPLOAD -bor $UPDP_UPLOAD_ALWAYS)
    $uploadResult = [PrintRxerDriverApi]::UploadPrinterDriverPackage($null, $infPath, $environment, $uploadFlags, [IntPtr]::Zero, $destInfPathBuffer, [ref]$destInfPathLength)
    if ($uploadResult -ne 0) {
        throw "UploadPrinterDriverPackage failed with $(Format-HResult $uploadResult)."
    }

    $uploadedInfPath = $destInfPathBuffer.ToString()
    if ([string]::IsNullOrWhiteSpace($uploadedInfPath)) {
        throw 'UploadPrinterDriverPackage succeeded but did not return a destination INF path.'
    }

    Write-Step "Uploaded package to $uploadedInfPath"

    $driver = Get-PrinterDriver -Name $driverName -ErrorAction SilentlyContinue
    if (-not $driver) {
        Write-Step 'Registering printer driver with Add-PrinterDriver.'
        try {
            Add-PrinterDriver -Name $driverName -InfPath $uploadedInfPath -ErrorAction Stop
        } catch {
            Write-Warning "Add-PrinterDriver failed: $($_.Exception.Message). Trying InstallPrinterDriverFromPackage."
            try {
                $installResult = [PrintRxerDriverApi]::InstallPrinterDriverFromPackage($null, $uploadedInfPath, $driverName, $environment, [uint32]$IPDFP_COPY_ALL_FILES)
                if ($installResult -ne 0) {
                    throw "InstallPrinterDriverFromPackage returned $(Format-HResult $installResult)."
                }
            } catch {
                Write-Warning "InstallPrinterDriverFromPackage failed: $($_.Exception.Message). Falling back to PrintUIEntry."
                Start-Process -FilePath $rundll32Exe -ArgumentList @(
                    'printui.dll,PrintUIEntry',
                    '/ia',
                    '/m', $driverName,
                    '/h', 'x64',
                    '/v', 'Type 3 - User Mode',
                    '/f', $uploadedInfPath
                ) -Wait
            }
        }
    }

    $driver = Get-PrinterDriver -Name $driverName -ErrorAction SilentlyContinue
    if (-not $driver) {
        throw "The printer driver '$driverName' is still not installed after the package install attempt."
    }

    if ($CreateQueue) {
        Write-Step 'Creating or updating printRxer queue.'
        $arguments = @(
            '-ExecutionPolicy', 'Bypass',
            '-File', $queueScript
        )
        if ($SetAsDefault) {
            $arguments += '-SetAsDefault'
        }

        & $powershellExe $arguments
        if ($LASTEXITCODE -ne 0) {
            throw 'Queue installation failed after the driver package was installed.'
        }
    }

    Write-Host "Installed printer driver $driverName"
    Assert-HardenedPortMonitorFileAcl -Path $portMonitorDllPath
    Write-Host "Catalog: $catalogPath"
    Write-Host "Catalog signer: $($signature.SignerCertificate.Subject) ($($signature.SignerCertificate.Thumbprint))"
    Write-Host "Log: $logPath"
} finally {
    Stop-Transcript | Out-Null
}

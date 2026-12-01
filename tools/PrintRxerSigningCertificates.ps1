# Shared helpers for PrintRxer driver-signing certificate import and removal.
# Dot-source this file from install/uninstall scripts. Do not run it directly
# unless invoking Uninstall-PrintRxerImportedSigningCertificates.

[CmdletBinding()]
param(
    [switch]$UninstallImportedCertificates
)

$script:PrintRxerTestCertificateSubject = 'CN=PrintRxer Driver Test'
$script:PrintRxerImportedCertificateRecordPath = 'C:\ProgramData\printRxer\config\imported-signing-certificates.json'

function Get-PrintRxerCertificateStores {
    param(
        [switch]$IncludePersonal
    )

    $stores = @(
        @{ Name = 'Root'; Path = 'Cert:\LocalMachine\Root' },
        @{ Name = 'TrustedPublisher'; Path = 'Cert:\LocalMachine\TrustedPublisher' }
    )
    if ($IncludePersonal) {
        $stores += @{ Name = 'My'; Path = 'Cert:\LocalMachine\My' }
    }
    return $stores
}

function Read-PrintRxerImportedCertificateRecords {
    if (-not (Test-Path -LiteralPath $script:PrintRxerImportedCertificateRecordPath)) {
        return @()
    }

    try {
        $raw = Get-Content -LiteralPath $script:PrintRxerImportedCertificateRecordPath -Raw -ErrorAction Stop
        if ([string]::IsNullOrWhiteSpace($raw)) {
            return @()
        }
        $parsed = $raw | ConvertFrom-Json
        if ($null -eq $parsed) {
            return @()
        }
        return @($parsed)
    } catch {
        Write-Warning "Could not read imported signing-certificate records: $($_.Exception.Message)"
        return @()
    }
}

function Write-PrintRxerImportedCertificateRecords {
    param(
        [Parameter(Mandatory = $true)]
        [object[]]$Records
    )

    $directory = Split-Path -Parent $script:PrintRxerImportedCertificateRecordPath
    New-Item -ItemType Directory -Path $directory -Force | Out-Null
    $json = @($Records) | ConvertTo-Json -Depth 5
    Set-Content -LiteralPath $script:PrintRxerImportedCertificateRecordPath -Value $json -Encoding UTF8
}

function Record-PrintRxerImportedCertificate {
    param(
        [Parameter(Mandatory = $true)][string]$Thumbprint,
        [Parameter(Mandatory = $true)][string]$Subject,
        [Parameter(Mandatory = $true)][string[]]$Stores
    )

    $normalized = $Thumbprint.Replace(' ', '').ToUpperInvariant()
    $records = [System.Collections.Generic.List[object]]::new()
    foreach ($existing in (Read-PrintRxerImportedCertificateRecords)) {
        if (($existing.Thumbprint -replace '\s+', '').ToUpperInvariant() -ne $normalized) {
            $records.Add($existing)
        }
    }

    $union = New-Object System.Collections.Generic.List[string]
    foreach ($store in $Stores) {
        if (-not $union.Contains($store)) {
            $union.Add($store)
        }
    }

    $records.Add([pscustomobject]@{
        Thumbprint   = $normalized
        Subject      = $Subject
        Stores       = @($union)
        ImportedUtc  = [DateTime]::UtcNow.ToString('o')
    })
    Write-PrintRxerImportedCertificateRecords -Records @($records)
}

function Import-PrintRxerSigningCertificate {
    param(
        [Parameter(Mandatory = $true)][string]$CertificatePath,
        [string]$ExpectedThumbprint,
        [switch]$AllowTrustedRootImport,
        [switch]$AllowTestCertificate
    )

    if (-not (Test-Path -LiteralPath $CertificatePath)) {
        throw "Signing certificate file not found: $CertificatePath"
    }

    $cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 (Resolve-Path -LiteralPath $CertificatePath)
    $thumbprint = $cert.Thumbprint.ToUpperInvariant()
    if (-not [string]::IsNullOrWhiteSpace($ExpectedThumbprint)) {
        $expected = ($ExpectedThumbprint -replace '\s+', '').ToUpperInvariant()
        if ($thumbprint -ne $expected) {
            throw "The certificate at '$CertificatePath' has thumbprint $thumbprint, which does not match the requested thumbprint $expected."
        }
    }

    if ($cert.Subject -eq $script:PrintRxerTestCertificateSubject -and -not $AllowTestCertificate) {
        throw "Refusing to import the PrintRxer test certificate ($($cert.Subject)). Production installs must use a hospital CA or attestation-signed driver. Developer lab use requires -AllowTestCertificate."
    }

    $stores = @('TrustedPublisher')
    Import-Certificate -FilePath $CertificatePath -CertStoreLocation 'Cert:\LocalMachine\TrustedPublisher' | Out-Null
    Write-Host "Imported signing certificate '$($cert.Subject)' ($thumbprint) into LocalMachine\TrustedPublisher."

    if ($AllowTrustedRootImport) {
        Import-Certificate -FilePath $CertificatePath -CertStoreLocation 'Cert:\LocalMachine\Root' | Out-Null
        $stores += 'Root'
        Write-Warning "Also imported the certificate into LocalMachine\Root because -AllowTrustedRootImport was specified. Prefer deploying hospital root CAs with IT policy (GPO/Intune) instead of the installer."
    }

    Record-PrintRxerImportedCertificate -Thumbprint $thumbprint -Subject $cert.Subject -Stores $stores
    return $thumbprint
}

function Remove-PrintRxerCertificateFromStore {
    param(
        [Parameter(Mandatory = $true)][string]$StorePath,
        [string]$Thumbprint,
        [string]$Subject
    )

    $certs = @(Get-ChildItem -Path $StorePath -ErrorAction SilentlyContinue)
    foreach ($cert in $certs) {
        $matchesThumbprint = (-not [string]::IsNullOrWhiteSpace($Thumbprint)) -and ($cert.Thumbprint.ToUpperInvariant() -eq ($Thumbprint -replace '\s+', '').ToUpperInvariant())
        $matchesSubject = (-not [string]::IsNullOrWhiteSpace($Subject)) -and ($cert.Subject -eq $Subject)
        if ($matchesThumbprint -or $matchesSubject) {
            Write-Host "Removing certificate '$($cert.Subject)' ($($cert.Thumbprint)) from $StorePath."
            Remove-Item -LiteralPath $cert.PSPath -Force
        }
    }
}

function Uninstall-PrintRxerImportedSigningCertificates {
    $removed = $false

    foreach ($record in (Read-PrintRxerImportedCertificateRecords)) {
        $stores = @($record.Stores)
        if ($stores.Count -eq 0) {
            $stores = @('TrustedPublisher', 'Root')
        }
        foreach ($storeName in $stores) {
            $path = "Cert:\LocalMachine\$storeName"
            Remove-PrintRxerCertificateFromStore -StorePath $path -Thumbprint ([string]$record.Thumbprint)
            $removed = $true
        }
    }

    # Always clean leftover test certificates from earlier installer versions,
    # even when no import record exists.
    foreach ($store in (Get-PrintRxerCertificateStores -IncludePersonal)) {
        Remove-PrintRxerCertificateFromStore -StorePath $store.Path -Subject $script:PrintRxerTestCertificateSubject
    }

    if (Test-Path -LiteralPath $script:PrintRxerImportedCertificateRecordPath) {
        Remove-Item -LiteralPath $script:PrintRxerImportedCertificateRecordPath -Force
    }

    if (-not $removed) {
        Write-Host "No installer-imported signing certificates were recorded. Any leftover '$($script:PrintRxerTestCertificateSubject)' certificates were still removed if present."
    }
}

if ($UninstallImportedCertificates) {
    Uninstall-PrintRxerImportedSigningCertificates
}

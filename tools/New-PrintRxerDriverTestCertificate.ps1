#Requires -RunAsAdministrator

<#
.SYNOPSIS
    Creates a local lab-only code-signing certificate for PrintRxer driver catalog experiments.

.DESCRIPTION
    This script is for developer machines and isolated labs only. It is not used by the
    production installer. Do not import the resulting certificate into Trusted Root or
    Trusted Publishers on hospital endpoints.

    The production install path never generates this certificate and will refuse to trust
    a catalog signed with it unless -AllowTestCertificate is passed explicitly.
#>

[CmdletBinding()]
param(
    [string]$Subject = 'CN=PrintRxer Driver Test',
    [string]$OutputCertificatePath,
    [switch]$ImportForLocalLab
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Write-Warning "This creates a self-signed lab certificate. Do not use it on hospital endpoints or in a release bundle that will be handed to IT."

$certificate = Get-ChildItem Cert:\LocalMachine\My -ErrorAction SilentlyContinue |
    Where-Object { $_.Subject -eq $Subject } |
    Sort-Object NotAfter -Descending |
    Select-Object -First 1

if (-not $certificate) {
    $certificate = New-SelfSignedCertificate `
        -Type CodeSigningCert `
        -Subject $Subject `
        -FriendlyName 'PrintRxer Driver Test Certificate (lab only)' `
        -CertStoreLocation 'Cert:\LocalMachine\My' `
        -KeyExportPolicy Exportable `
        -KeyAlgorithm RSA `
        -KeyLength 2048 `
        -HashAlgorithm SHA256 `
        -NotAfter (Get-Date).AddYears(1)
    Write-Host "Created lab certificate $Subject ($($certificate.Thumbprint)). The private key is exportable and is stored in LocalMachine\My on this machine only."
} else {
    Write-Host "Reusing existing lab certificate $Subject ($($certificate.Thumbprint))."
}

if (-not [string]::IsNullOrWhiteSpace($OutputCertificatePath)) {
    $parent = Split-Path -Parent $OutputCertificatePath
    if (-not [string]::IsNullOrWhiteSpace($parent)) {
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
    }
    Export-Certificate -Cert $certificate -FilePath $OutputCertificatePath -Force | Out-Null
    Write-Host "Exported public certificate to $OutputCertificatePath"
}

if ($ImportForLocalLab) {
    . (Join-Path $PSScriptRoot 'PrintRxerSigningCertificates.ps1')
    if ([string]::IsNullOrWhiteSpace($OutputCertificatePath)) {
        $OutputCertificatePath = Join-Path $env:TEMP 'PrintRxerDriverTest.cer'
        Export-Certificate -Cert $certificate -FilePath $OutputCertificatePath -Force | Out-Null
    }
    Import-PrintRxerSigningCertificate `
        -CertificatePath $OutputCertificatePath `
        -ExpectedThumbprint $certificate.Thumbprint `
        -AllowTrustedRootImport `
        -AllowTestCertificate
    Write-Warning "Imported the lab certificate into TrustedPublisher and Root on this machine because -ImportForLocalLab was specified. Uninstall with: powershell -File .\tools\PrintRxerSigningCertificates.ps1 -UninstallImportedCertificates"
}

Write-Host "Thumbprint: $($certificate.Thumbprint)"

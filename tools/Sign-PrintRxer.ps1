[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$CertThumbprint,

    [string]$Path = ".",

    [string]$TimestampServer = "http://timestamp.digicert.com",

    [switch]$IncludeDriverCatalog
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$powershellExe = Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
$normalizedThumbprint = ($CertThumbprint -replace '\s+', '').ToUpperInvariant()
$root = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)

$cert = Get-ChildItem -Path Cert:\CurrentUser\My, Cert:\LocalMachine\My -ErrorAction SilentlyContinue |
    Where-Object { $_.Thumbprint -eq $normalizedThumbprint } |
    Select-Object -First 1

if ($null -eq $cert) {
    throw "Code-signing certificate with thumbprint '$normalizedThumbprint' was not found in CurrentUser\My or LocalMachine\My."
}

Write-Host "Signing files under $root with '$($cert.Subject)' ($normalizedThumbprint)."

$targets = Get-ChildItem -LiteralPath $root -Recurse -File -ErrorAction Stop |
    Where-Object {
        ($_.Extension -in @('.exe', '.dll', '.ps1', '.msi')) -and
        ($_.FullName -notlike '*\driver-package\*')
    }

foreach ($target in $targets) {
    $sigArgs = @{
        FilePath      = $target.FullName
        Certificate   = $cert
        HashAlgorithm = 'SHA256'
    }
    if (-not [string]::IsNullOrWhiteSpace($TimestampServer)) {
        $sigArgs['TimestampServer'] = $TimestampServer
    }

    $result = Set-AuthenticodeSignature @sigArgs
    $verify = Get-AuthenticodeSignature -LiteralPath $target.FullName
    if ($null -eq $verify.SignerCertificate -or $verify.SignerCertificate.Thumbprint -ne $normalizedThumbprint) {
        throw "Authenticode signing failed for '$($target.FullName)' with status '$($result.Status)' ($($result.StatusMessage))."
    }

    Write-Host "Signed $($target.FullName)"
}

if ($IncludeDriverCatalog) {
    $catalog = Get-ChildItem -LiteralPath $root -Recurse -Filter 'printrxerxpsdrv.cat' -File -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if ($null -eq $catalog) {
        throw "No printrxerxpsdrv.cat was found under $root. Stage one with tools/Build-PrintRxerDriverPackage.ps1 -GenerateCatalog first."
    }

    $signtool = $null
    foreach ($pattern in @(
        'C:\Program Files (x86)\Windows Kits\10\bin\*\x64\signtool.exe',
        'C:\Program Files\Windows Kits\10\bin\*\x64\signtool.exe'
    )) {
        $signtool = Get-ChildItem $pattern -File -ErrorAction SilentlyContinue |
            Sort-Object FullName -Descending |
            Select-Object -First 1 -ExpandProperty FullName
        if ($signtool) { break }
    }

    if (-not $signtool) {
        throw "signtool.exe was not found. Install the Windows SDK/WDK to sign the driver catalog, or have IT sign $catalog with their catalog-signing process."
    }

    $store = if (Test-Path "Cert:\LocalMachine\My\$normalizedThumbprint") { @('/sm', '/s', 'My') } else { @('/s', 'My') }
    & $signtool sign /v /fd SHA256 /sha1 $normalizedThumbprint @store /tr $TimestampServer /td SHA256 $catalog.FullName
    if ($LASTEXITCODE -ne 0) {
        throw "signtool failed while signing $($catalog.FullName)."
    }

    Write-Host "Signed driver catalog $($catalog.FullName)"
}

Write-Host "Signing completed. Generate SHA256SUMS.txt after signing, never before."

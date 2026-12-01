[CmdletBinding()]
param(
    [string]$Output = ".\dist\printRxer.cdx.json",
    [string]$Version = "1.0.0"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$generated = (Get-Date).ToUniversalTime().ToString('o')
$components = @(
    @{ name = 'printRxer'; version = $Version; type = 'application'; description = 'First-party print capture and handoff application.'; licenseId = 'MIT' },
    @{ name = 'HealthMailer'; version = $Version; type = 'application'; description = 'First-party Outlook/Healthmail sending application.'; licenseId = 'MIT' },
    @{ name = 'PrintRxerPortMonitor'; version = $Version; type = 'library'; description = 'First-party Windows print port monitor (C).'; licenseId = 'MIT' },
    @{ name = 'Microsoft.NETCore.App'; version = '10.0'; type = 'library'; description = 'Shared .NET 10 runtime, installed and patched on the target machine.' },
    @{ name = 'Microsoft.WindowsDesktop.App'; version = '10.0'; type = 'library'; description = 'Shared .NET 10 Desktop Runtime (Windows Forms/WPF), installed and patched on the target machine.' }
)

# This suite has no NuGet package references. The SBOM is therefore the
# first-party components plus the shared, IT-patchable .NET 10 desktop runtime.
$sbom = [ordered]@{
    bomFormat    = 'CycloneDX'
    specVersion  = '1.6'
    serialNumber = 'urn:uuid:' + [guid]::NewGuid().ToString()
    version      = 1
    metadata     = @{
        timestamp = $generated
        component = @{ name = 'printRxer suite'; version = $Version; type = 'application'; licenses = @(@{ license = @{ id = 'MIT' } }) }
        tools     = @(@{ name = 'New-PrintRxerSbom.ps1'; vendor = 'printRxer suite' })
    }
    components   = @($components | ForEach-Object {
        $item = [ordered]@{
            type        = $_.type
            name        = $_.name
            version     = $_.version
            description = $_.description
        }
        if ($_.ContainsKey('licenseId') -and -not [string]::IsNullOrWhiteSpace($_.licenseId)) {
            $item.licenses = @(@{ license = @{ id = $_.licenseId } })
        }
        $item
    })
}

$destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
($sbom | ConvertTo-Json -Depth 8) | Set-Content -LiteralPath $destination -Encoding UTF8
Write-Host "Wrote CycloneDX SBOM to $destination"
Write-Host "There are no third-party NuGet dependencies to list. Keep this file next to SHA256SUMS.txt in the release bundle."

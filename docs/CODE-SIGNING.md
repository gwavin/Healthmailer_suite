# Signing HealthMailer releases

The lowest deployment effort is to give IT a release already signed by the approved publisher. IT then verifies the publisher and deploys it under its normal application-control policy. They should not need to build the app, generate a certificate, or import a new certificate on each workstation.

## Recommended arrangement

1. Agree who the publisher is: the organisation that owns and releases the software, or the hospital if it will sign internally.
2. Use that publisher's existing code-signing service if available. Otherwise, evaluate a publicly trusted signing service such as Microsoft Azure Artifact Signing, subject to publisher eligibility and identity verification. An existing hospital internal code-signing certificate is also practical for managed hospital PCs, provided IT already distributes the required trust and application-control policy centrally.
3. Keep private keys in the signing service or approved secure key store. Deployment staff receive signed files, never the private key or its password.
4. Automate SHA-256 signing and trusted timestamping after publishing the final binaries. Sign HealthMailer.exe, HealthMailerSetup.exe and the suite launcher when distributed. For the full suite, inventory and sign the remaining application executables, native libraries and applicable PowerShell scripts too. Treat the printer driver/catalog as a separate signing requirement.
5. Verify signatures against the expected publisher, then generate release hashes/manifests and ZIPs. Do not modify or republish a binary after signing it. Repeat for every release.

## Built-in release signing support

`tools\New-PrintRxerSuiteReleaseBundle.ps1` includes an optional Authenticode SHA-256 signing and verification stage (`-SignCertThumbprint` and `-TimestampServer`) that runs **before** `SHA256SUMS.txt` manifests and ZIP archives are generated:

```powershell
& "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -File .\tools\New-PrintRxerSuiteReleaseBundle.ps1 `
    -SignCertThumbprint "<APPROVED_CODE_SIGNING_THUMBPRINT>" `
    -TimestampServer "http://timestamp.digicert.com"
```

When `-SignCertThumbprint` is omitted, bundles build unsigned (`SigningState: unsigned` in `BUILD-METADATA.txt`).

You can also sign an already-published folder with `tools\Sign-PrintRxer.ps1`:

```powershell
& "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -File .\tools\Sign-PrintRxer.ps1 `
    -CertThumbprint "<APPROVED_CODE_SIGNING_THUMBPRINT>" `
    -Path .\dist\printRxerSuite-<version> `
    -TimestampServer "http://timestamp.digicert.com" `
    -IncludeDriverCatalog
```

The XPS driver catalog is a separate Windows driver-signing track. Do not use the lab-only `CN=PrintRxer Driver Test` certificate on production machines, and do not import any test certificate into LocalMachine\Root. Have hospital IT or a Windows Hardware Dev Center / attestation process sign `printrxerxpsdrv.cat` with an approved certificate. After signing, regenerate `SHA256SUMS.txt`.

## Minimal IT request

“Can we use your existing approved code-signing service for HealthMailer releases? Please confirm the publisher identity, who may submit releases for signing, and the application-control policy needed for deployment. We can provide final tested binaries and a repeatable signing/verification step; private keys can remain entirely under your control.”

If the publisher signs publicly before handoff, IT mainly needs to approve deployment and any publisher rules required locally. Signing establishes publisher identity and file integrity; it does not replace clinical/governance approval, administrator permissions, or guarantee that every endpoint policy or reputation check will accept the app.

## Official references

- [Microsoft code-signing options](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options)
- [Artifact Signing trust models](https://learn.microsoft.com/en-us/azure/artifact-signing/concept-trust-models)
- [Artifact Signing setup and identity validation](https://learn.microsoft.com/en-us/azure/artifact-signing/quickstart)
- [SignTool signing and verification](https://learn.microsoft.com/en-us/windows/win32/seccrypto/signtool)
- [Authenticode timestamping](https://learn.microsoft.com/en-us/windows/win32/seccrypto/time-stamping-authenticode-signatures)

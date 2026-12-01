# PrintRxer XPS driver package

This folder holds the staged Type 3 XPS package used by `Install-PrintRxerDriver.ps1 -UsePrebuiltPackage`.

The INF is package-aware and depends on the inbox Microsoft XPS core driver (`CoreDriverDependencies={D20EA372-DD35-4950-9ED8-A6335AFE79F5}`). `ConfigFile=PrintConfig.dll` therefore refers to the core-driver copy already on Windows; this package does not ship or redistribute `PrintConfig.dll`.

A signed catalog (`printrxerxpsdrv.cat`) is required to install the driver on 64-bit Windows. This repository no longer includes a self-signed test catalog or test root certificate.

To stage and catalog the package on a machine with the Windows Driver Kit:

```powershell
powershell -File .\tools\Build-PrintRxerDriverPackage.ps1 -GenerateCatalog
powershell -File .\tools\Sign-PrintRxer.ps1 -CertThumbprint <IT_CERT_THUMBPRINT> -IncludeDriverCatalog
```

See `docs/CODE-SIGNING.md`.

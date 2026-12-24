# Reporting a security concern

For private reports, use **Security → Report a vulnerability** if the option is available on GitHub. Otherwise, open a public issue asking for a private contact method. Leave sensitive details out of the issue.

Include the MaysaPad version, Windows version, affected component and expected behavior in your private report. Keep account credentials, recordings, library databases, personal file paths and device identifiers private.

## Verify your download

Download the [checksum list](https://github.com/yuskandemir/MaysaPad/releases/download/v1.0.0/MaysaPad-1.0.0-SHA256.txt) and the installer from the [same release](https://github.com/yuskandemir/MaysaPad/releases/tag/v1.0.0). Open PowerShell in the download folder and run the following.

```powershell
$file = 'MaysaPad-Setup-1.0.0-win-x64.exe'
$hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $file).Hash
$entries = Get-Content -LiteralPath .\MaysaPad-1.0.0-SHA256.txt
if ($entries -notcontains "$hash  $file") { throw 'Checksum mismatch' }
'Checksum matches'
```

A mismatch means the file differs from the one listed. Do not run it. The same check works for a ZIP by changing `$file` to its filename.

The MaysaPad 1.0.0 app and installer are unsigned. Matching a checksum verifies the file against the list. It cannot establish who published the list. The experimental microphone extension is excluded from the release binaries.

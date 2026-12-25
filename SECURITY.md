# Security

Please report a vulnerability privately, through
[Report a vulnerability](https://github.com/NemesLaszlo/azure-blob-point-in-time-downloader/security/advisories/new) on the
Security tab, not in a public issue. Leave real keys and data out of the report.

Fixes go into the latest version.

What the program does to protect you:

- It only reads from Azure, and it writes only below the destination folder and to the report file. Blob names that could lead
  elsewhere are refused.
- Keys, tokens and connection strings are never printed and never written to the report. A SAS token is not sent over http,
  except to an emulator on the same machine.
- Control characters in blob names are replaced before they reach the terminal or a log.
- The release has a `SHA256SUMS` file, and an attestation that says which workflow run built each file and the image:
  `gh attestation verify blobdl-1.0.0-linux-x64.tar.gz --repo NemesLaszlo/azure-blob-point-in-time-downloader`

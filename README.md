# Azure Blob point-in-time downloader

**Download a container from Azure Blob Storage as it is, or as it was last Tuesday at 18:00**

[![CI](https://github.com/NemesLaszlo/azure-blob-point-in-time-downloader/actions/workflows/ci.yml/badge.svg)](https://github.com/NemesLaszlo/azure-blob-point-in-time-downloader/actions/workflows/ci.yml)
[![CodeQL](https://github.com/NemesLaszlo/azure-blob-point-in-time-downloader/actions/workflows/codeql.yml/badge.svg)](https://github.com/NemesLaszlo/azure-blob-point-in-time-downloader/actions/workflows/codeql.yml)
[![.NET 10](https://img.shields.io/badge/.NET-10-512bd4)](https://dotnet.microsoft.com/download)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue)](LICENSE)

With blob versioning on, Azure keeps every old version of every blob. Getting a whole folder back as it was at one moment
is still work: list the versions, find the right one for each blob, download them one by one. `blobdl` does that with one
option:

```bash
blobdl -a mystorage -c backups -d ./restore --as-of 2026-12-22T18:00:00Z
```

Without `--as-of` it downloads what is there now. Either way it checks every file, downloads only what differs from the
local folder, and says so when something is missing.

[![Blobs with several versions in a container; blobdl lists them, picks the version of the given time, downloads and checks it; the result is a folder, a report and an exit code](docs/diagrams/overview.png)](docs/architecture.md)

## When to use it, and when not

| You want to | Use |
|---|---|
| Get a file, a folder or a container back as it was at a given time | `blobdl --as-of` |
| Keep a checked local copy, with a report for each run | `blobdl` from cron, Task Scheduler or Kubernetes |
| Copy terabytes as fast as possible, upload, or copy between accounts | [AzCopy](https://learn.microsoft.com/azure/storage/common/storage-use-azcopy-v10) |
| Roll a container back inside Azure | [Point-in-time restore](https://learn.microsoft.com/azure/storage/blobs/point-in-time-restore-overview) |

`blobdl` only reads from Azure. Locally it replaces files whose blobs have changed, and never deletes a file because its blob is gone.

## Install

Download the program for your system from the [latest release](https://github.com/NemesLaszlo/azure-blob-point-in-time-downloader/releases/latest)
and unpack it to a folder in your `PATH`, such as `/usr/local/bin`. It is one file, and it needs no .NET on the machine.

The programs are not signed with a paid certificate. Compare the checksum of the archive with `SHA256SUMS` in the release.
After that, on macOS, allow a file from the browser with `xattr -d com.apple.quarantine blobdl`.

Or use the image:

```bash
mkdir -p restore   # otherwise Docker creates it, for root
docker run --rm -v "$PWD/restore:/data" -e AZURE_STORAGE_KEY --user "$(id -u):$(id -g)" \
  ghcr.io/nemeslaszlo/blobdl -a mystorage -c backups -d /data
```

Or build it with the .NET 10 SDK: `dotnet publish Blobdl -r linux-x64 -o out` (or `win-x64`, `osx-arm64` and so on).

## Sign in

`blobdl` uses your `az login`, or the managed identity of the machine. The identity needs the role
*Storage Blob Data Reader*. An account key, a SAS token or a connection string work too, from an environment variable:

```bash
export AZURE_STORAGE_KEY=...
```

[Signing in](docs/signing-in.md) has the details.

## Examples

```bash
# One blob, into ./downloads/report.pdf
blobdl -a mystorage -c backups -p 2026/report.pdf -d ./downloads

# A folder and everything in it
blobdl -a mystorage -c backups -p 2026 -r -d ./downloads

# Only some files, and first only a look
blobdl -a mystorage -c backups -d ./downloads --include "*.csv" --exclude "tmp/**" --dry-run

# As it was, without the blobs that somebody deleted since
blobdl -a mystorage -c backups -d ./restore --as-of 2026-12-22T18:00:00Z --skip-deleted --report restore.json
```

Run the same command again and only new or changed blobs are downloaded:

```text
0 downloaded (0 B), 1000 unchanged, 0 failed, in 1.6 s
```

## Options

| Option | Meaning |
|---|---|
| `-a`, `--storage-account-name` | Storage account. Default: `AZURE_STORAGE_ACCOUNT` |
| `-c`, `--container` | Container. Required |
| `-d`, `--destination` | Local folder. Required; it is created when it does not exist |
| `-p`, `--path` | A blob, or a folder together with `-r`. Without it, the whole container |
| `-r`, `--recursive` | The path is a folder |
| `--as-of` | A time with its zone, such as `2026-12-22T18:00:00Z` or `2026-12-22T19:00:00+01:00` |
| `--skip-deleted` | With `--as-of`: leave out blobs that are deleted today. Azure does not tell when that happened |
| `--include`, `--exclude` | Patterns, relative to the folder of `-p`. `*.csv` matches in every folder, `logs/*.csv` in one, `logs/**` everything below. Case matters. Can be repeated |
| `--dry-run` | Show what would be downloaded |
| `--report` | Write a JSON report about every file |
| `--parallel` | Files at the same time, 1 to 64. Default: 8 |
| `--auth` | `auto`, `entra` or `anonymous` |
| `--endpoint` | Blob endpoint of another cloud, a custom domain or the emulator |
| `-q`, `--quiet` | Print only errors and the summary |
| `-k`, `--storage-account-key` | Account key. Others can see it in the process list; prefer `AZURE_STORAGE_KEY` |

| Exit code | Meaning |
|---|---|
| 0 | Every file is there and was checked. With `--dry-run`: no problem was found |
| 1 | Some files failed, or the report could not be written. The other files are complete |
| 2 | The command line or the sign-in settings are wrong |
| 3 | Nothing was downloaded: no access, no such container, or nothing matched |
| 130 | Cancelled |

## Guides

- [Point in time](docs/point-in-time.md): what can come back, what cannot, and how to prepare the account
- [Signing in](docs/signing-in.md): Entra ID, managed identities, keys, SAS tokens, other clouds
- [Scheduled runs](docs/scheduled-runs.md): cron, Windows Task Scheduler, Kubernetes
- [Files and the report](docs/files-and-report.md): checks, names, partial files, the JSON format
- [Architecture](docs/architecture.md): how the program is built

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md). Report security problems
[privately](https://github.com/NemesLaszlo/azure-blob-point-in-time-downloader/security/advisories/new). Changes are listed
in the [changelog](CHANGELOG.md).

## License

[MIT](LICENSE). Copyright (c) 2024-2026 László Nemes.

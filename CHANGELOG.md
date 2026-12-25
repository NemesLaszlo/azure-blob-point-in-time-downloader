# Changelog

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow
[Semantic Versioning](https://semver.org/). The options, the exit codes and the report format are what a version number is
about.

## [Unreleased]

## [1.0.0] - 2026-12-25

The first release with a version. The program was one file called `Azure.Blob.Downloader` before.

### Added

- `--as-of` downloads blobs as they were at a given time, from the versions that Azure keeps. `--skip-deleted` leaves out blobs
  that have been deleted since.
- Sign-in with Microsoft Entra ID, a SAS token or a connection string, and account keys from the environment.
- Every file is checked. Files that are already there are not downloaded again.
- `--include`, `--exclude`, `--dry-run`, `--parallel`, `--report`, `--quiet`, `--auth` and `--endpoint`.
- Programs for Windows, Linux and macOS that need no .NET, and a Docker image.

### Changed

- The program is called `blobdl`. The options `-a`, `-k`, `-c`, `-p`, `-d` and `-r` stay as they were, but `-a` and `-k` can be
  left out now.
- Several files are downloaded at the same time.
- A failed run ends with an exit code other than 0. It was always 0 before.
- An empty result is an error, with exit code 3.
- On Windows, characters that a file name cannot have are written as `%` and their code.

### Fixed

- `-p folder1 -r` no longer downloads `folder10/` and `folder1.txt` too.
- A blob name with `..` can no longer lead out of the destination folder.
- Names with double spaces, or with spaces next to a slash, are found.
- A missing blob no longer leaves an empty file, nor a broken download a file that looks complete.
- A single blob can be downloaded into a folder that does not exist yet.

[Unreleased]: https://github.com/NemesLaszlo/azure-blob-point-in-time-downloader/compare/v1.0.0...HEAD
[1.0.0]: https://github.com/NemesLaszlo/azure-blob-point-in-time-downloader/releases/tag/v1.0.0

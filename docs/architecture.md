# Architecture

![Blobs with several versions in a container; blobdl lists them, picks the version of the given time, downloads and checks it; the result is a folder, a report and an exit code](diagrams/overview.png)

One console program, `Blobdl`, on three packages: `Azure.Storage.Blobs`, `Azure.Identity` and `System.CommandLine`.

| Class | Does |
|---|---|
| `Cli` | Turns the command line into `Settings` |
| `StorageAccess` | Chooses the sign-in and makes the client |
| `DownloadRun` | Runs the steps, prints, writes the report, decides the exit code |
| `BlobLister` | Lists the blobs, or their versions with `--as-of` |
| `VersionPicker` | Decides which version of a blob was current at a time. Pure logic, no network |
| `LocalPaths` | Turns blob names into safe paths. Pure logic |
| `PathComparer` | Finds out whether the destination sees two names as one file |
| `DownloadPlan` | Applies the patterns, and finds names that cannot stand side by side |
| `FileDownloader` | Compares, downloads, checks and renames one file |
| `RunReport` | The JSON report |

## Decisions

- **A reported problem is better than a wrong file.** Where the list shows that the content of a time is gone, the blob fails.
  No other version takes its place.
- **Plan first, then download.** The whole list is read before the first download. That costs memory, but conflicts between names
  are found before anything is written, and `--dry-run` shows exactly what a run would do.
- **Every download is tied to an ETag.** It is the listed one; a blob that changed during the run is looked up again, but not with
  `--as-of`. Names can be rewritten on their way (`x/../a` arrives as `a`), and blobs change
  while a run goes on. Azure refuses a download whose ETag does not fit, so another blob's content cannot get into a file.
- **An own chain of credentials instead of `DefaultAzureCredential`.** With Azure.Identity 1.21 and Azure.Core 1.60, that class
  stopped at the missing managed identity of a developer's machine and never reached the Azure CLI (seen on 2026-12-25).
- **No trimming.** Azure.Identity loads types by reflection. The program is about 40 MB because it brings .NET with it.

## Speed

Measured on 2026-12-25 from one computer over the internet, with the default of 8 files at a time, against the first version
of this tool, which downloaded one file after the other:

| | Before | Now |
|---|---|---|
| 1000 blobs of 20 KB | 37 to 38 s | 6 s |
| The same again, nothing changed | 37 to 38 s | 2 s |
| One blob of 200 MB | 6 s | 5 to 8 s |

## The diagrams

They are made with [draw.io](https://www.drawio.com). Edit the `.drawio` file, then export it as PNG at 200% with a border
of 10.

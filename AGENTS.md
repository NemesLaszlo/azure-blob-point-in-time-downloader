# Agent workflow

How work happens in this repository, for any person or coding agent. Claude Code imports this file from `CLAUDE.md`.
The setup is [claude-code-harness](https://github.com/NemesLaszlo/claude-code-harness), cut down to what a single .NET
program needs. Contributors do not have to use it; `CONTRIBUTING.md` is enough for a pull request.

## The loop

| Step | Skill | What happens |
|---|---|---|
| Start | `start-work` | Reads the repo's state and sizes the change. Small: build it. Otherwise `plan-feature` drafts `_Plans/<topic>-YYYY-MM/PLAN.md`, `review-plan` reviews it, the owner approves. No code before that. |
| Build | `implement`, or directly for a small change | One builder agent per task, each with its test. |
| Review | `review-code` | Scope resolved with git, depth by size and risk, every finding refuted with quoted evidence, fixes re-reviewed until clean. |
| Finish | `finish-work` | Docs moved, checks with their numbers, a report with proposed commit messages. |

Also: `investigate` (root cause before fixing a bug you do not understand), `security-scan` (before a release),
`unslop` (every text a person will read).

A change is **small** when it touches a few files and none of the options, exit codes, report, version picking,
credentials or workflows. Anything else gets a plan.

## How a change lands

- Nothing is committed or pushed unless the owner asks. Never stash, reset, clean or check out over uncommitted work.
- Contributors open a pull request against `main`; the checks in `ci.yml` and `codeql.yml` must pass.
- A commit holds one coherent change with its tests and docs, staged by name. The subject says what changed, in the
  imperative; the body says why. No plan or finding ids, no AI co-author trailers or "Generated with" lines.
- Never force-push `main`.

## Plans and evidence

Plans (`_Plans/`) and review packs (`.local/`) are git-ignored: they stay on the machine. A claim that something works
points at its proof: a test that fails without the change, a request and response pair, or a measured number. Say
plainly what was not verified, above all what only the emulator, and not Azure itself, has run.

## Models

Agents that plan, investigate or review correctness run on **fable**; agents that build, and the design side of
reviews, run on **opus**. A light review and a re-review are one agent on fable, with every lens. A review's serious
findings are refuted by the model that did not find them. When fable is not available, name opus for the run and record
that the second opinion was lost.

## Working together

- Uncommitted changes that are not yours belong to someone: never overwrite, stage or revert them; ask.
- One build or test run at a time: parallel `dotnet` runs collide on `bin` and `obj`. Review agents read, never build.

## Never

- Write code for a plan-size change before the plan is approved, or call work done before `review-code` is clean.
- Read or print secrets. Never put a key or a real connection string in code, a test, a sample, a doc or a commit.
- Weaken a test, an analyzer, a warning setting or a review step to make a change pass.
- Change an invariant below without the owner's decision recorded.

## This repository

### Layout

| Path | What |
|---|---|
| `Blobdl/` | The program, namespace `Blobdl`, output `blobdl`. `docs/architecture.md` says what each class does |
| `Blobdl.Tests/` | NUnit tests: unit tests, `RecordedAzureTests` (answers recorded from Azure), `LiveTests` (Azurite), `AzureTests` (Azure) |
| `docs/` | Guides linked from `README.md`, and the draw.io diagrams |
| `samples/kubernetes/` | A nightly job |
| `Dockerfile` | The image that `release.yml` pushes to ghcr.io |

### Commands and checks

```bash
dotnet build -c Release                       # 0 warnings; CI treats them as errors
dotnet test -c Release                        # live tests are skipped without their variables
dotnet format --verify-no-changes
docker build -t blobdl . && docker run --rm --read-only blobdl --version
```

Live tests against the emulator, for anything that reaches the storage service:

```bash
docker run -d --name blobdl-azurite -p 127.0.0.1:10000:10000 mcr.microsoft.com/azure-storage/azurite:3.38.0 azurite-blob --blobHost 0.0.0.0 --skipApiVersionCheck
BLOBDL_TEST_CONNECTION_STRING="UseDevelopmentStorage=true" dotnet test -c Release --filter TestCategory=Live
```

Azurite has no versions. A change to `VersionPicker`, `BlobLister` or the download by version is checked against Azure as
well: `BLOBDL_TEST_AZURE_CONNECTION_STRING`, an account with blob versioning on, and `--filter TestCategory=Azure`. Creating
anything in Azure needs the owner's yes, and it is deleted afterwards.

### Code

- C# with file-scoped namespaces, primary constructors where they fit, `internal` types in `Blobdl/`, fields without an
  underscore. Aim for lines up to 140 characters. `dotnet format` checks the namespaces, the usings and the layout; nothing
  checks the rest.
- Arguments, environment and output come in as parameters (`Cli.RunAsync`), so the tests call
  the program inside the test process.
- An error that ends the run is a `RunException` with a sentence that helps. A wrong option is an `AddError` in `Cli`, and a
  problem with one file fails that file while the run goes on. `IsExpected` in `DownloadRun` lists what may
  go wrong outside the program; anything else is a bug and is not dressed up as a message.
- Names of blobs, and what went wrong with them, pass `Text.Printable` before they are printed.
- Package versions are in `Directory.Packages.props` only.

### Environment and tests

- Any .NET 10 SDK (`global.json` takes the newest feature band). It signs in with one of
  `AZURE_STORAGE_CONNECTION_STRING`, `AZURE_STORAGE_KEY` and `AZURE_STORAGE_SAS_TOKEN`, otherwise with Microsoft Entra ID. The
  account is `-a` or `AZURE_STORAGE_ACCOUNT`; a connection string names it already.
- A run in Bash against the emulator, once it runs and has a container with blobs:
  `AZURE_STORAGE_CONNECTION_STRING=UseDevelopmentStorage=true dotnet run --project Blobdl -- -c <container> -d <folder>`.
- The unit tests and `RecordedAzureTests` need nothing. The live tests need Docker; remove `blobdl-azurite` afterwards.
- What a developer's machine does not show: a managed identity, the file systems of the other platforms, and versions
  without an Azure account. `ci.yml` runs the tests on Linux, Windows and macOS, the live tests on Linux only.

### Hard invariants and one-way doors

- A file under its final name is complete and checked. Unfinished content stays under `.blobdl-partial`.
- With `--as-of`, content that cannot be proven to be of that time is a failure, never a neighbouring version. What Azure
  does not tell is said in the output and in `docs/point-in-time.md`.
- Every download sends the listed ETag as `If-Match`.
- Nothing is written outside the destination, except the report. No local file is ever deleted, except the program's own
  partial files and what was at the path of `--report`. Nothing is written to Azure.
- Secrets never reach the output, an error or the report.
- Scripts depend on the options, the exit codes, the environment variables, the fields of the report and the local path of a
  blob. They are added to, never renamed or given another meaning. `-a -k -c -p -d -r` are from the first version and stay.
- `net10.0` is the only target until the owner decides otherwise.

### Releasing

Set `<Version>` in `Blobdl/Blobdl.csproj`, move the Unreleased lines in `CHANGELOG.md` under the new version, set the image
version in `samples/kubernetes/cronjob.yaml`, commit, then push the tag `v<version>`. `release.yml` runs the checks of
`ci.yml`, builds the programs and the image, and creates the GitHub release. A tag is the owner's to push.

The image is public. After a release, `docker logout ghcr.io` and `docker pull ghcr.io/nemeslaszlo/blobdl` show whether
everybody can still get it.

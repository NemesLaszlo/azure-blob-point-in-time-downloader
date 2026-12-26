# blobdl

@AGENTS.md

`AGENTS.md` (imported above) owns the loop, the landing rules and everything about this repo. `REVIEW.md` holds the
review questions. This file holds only what Claude Code needs on top of them.

`blobdl` is a console program on .NET 10. It downloads a container from Azure Blob Storage as it is, or as it was at a given
time (`--as-of`), checks every file and reports what it could not bring back. It only reads from Azure. It runs unattended, from cron or
Kubernetes, so scripts depend on its options, exit codes and report. It is released as one file for each platform and as an
image on ghcr.io.

## Where to work

Classes are in `Blobdl/`, tests in `Blobdl.Tests/`. Every path with a folder, `README.md` and the `Dockerfile` start at the
root of the repository.

| If the task touches... | Work in (`Blobdl/`) | Read first | Proven by (`Blobdl.Tests/`) |
|---|---|---|---|
| Options and the help text | `Cli.cs`, `Settings.cs` | `README.md` | `CliTests` |
| Signing in | `StorageAccess.cs` | `docs/signing-in.md` | `CliTests`, `LiveTests`; no test signs in with Entra ID |
| Which version was current at a time | `VersionPicker.cs`, `BlobLister.cs` | `docs/point-in-time.md` | `VersionPickerTests`, `RecordedAzureTests`, then `AzureTests` |
| Blob names as local paths, patterns, conflicts | `LocalPaths.cs`, `PathComparer.cs`, `DownloadPlan.cs`, `Text.cs` (`Glob`) | `docs/files-and-report.md` | `LocalPathsTests`, `DownloadPlanTests`, `TextTests`, `RecordedAzureTests` |
| Comparing, downloading, checking a file | `FileDownloader.cs` | `docs/architecture.md`, Decisions | `LiveTests`, `RecordedAzureTests`, `AzureTests` for versions |
| Output, exit codes, the report | `DownloadRun.cs`, `RunReport.cs`, `Text.cs` | `docs/files-and-report.md`, `docs/scheduled-runs.md` | `CliTests`, `LiveTests`, `TextTests` |
| Checks, releases, the image, the Kubernetes sample | `.github/workflows/`, `Dockerfile`, `samples/kubernetes/` | `AGENTS.md`, Releasing | the checks of the pull request; `release.yml` runs only on a tag, and nothing checks the sample |

## Rules

- Run the loop without being asked: `start-work` before the first edit of a code change, `review-code` after the
  last one, `finish-work` before saying anything is done. Say in one line which step you are on.
- Query Microsoft Learn (in `.mcp.json`) or Context7, if you have it, before coding against a library, SDK, CLI tool or
  GitHub action.
- C#: questions about a symbol (callers, implementations, unused code) go to the LSP tool first, if you have it; grep is
  for text in docs, settings and strings.
- What Azure does is looked up or tried, never assumed: the emulator has no versions, and the lists of Azure have surprises
  that `docs/point-in-time.md` explains.
- Models: agents that plan, investigate or review correctness run on **fable**; agents that build, and the design side
  of reviews, run on **opus**. A light review and a re-review are one agent on fable. Never downgrade an agent without asking.
- Builders do the building: a task or a fix goes to its builder agent, unless it is a one-line change.
- Ask questions as a choice of options with a recommendation first, one decision at a time.
- Apply `/unslop` to every commit message, report, plan, doc edit and comment.

## Agents

Each agent ends with project notes: what matters in this repo for its job.

| Agent | Role | Model |
|---|---|---|
| Feature Planner (`feature-planner`) | Plans against the options, the report and point-in-time correctness, read-only | fable |
| DeepDive (`deepdive`) | Root causes in version picking, downloads and sign-in, read-only | fable |
| Security Vulnerability Scanner (`security-vulnerability-scanner`) | Credentials, blob names as paths, the output, read-only | fable |
| Clean Code Architect (`clean-code-architect`) | The program in C#, its tests, the sample, docs | opus |
| DevOps Automator (`devops-automator`) | Workflows, the image, releases | opus |

## Which skill runs which agent

| Step | Skill | Agents |
|---|---|---|
| Start | `start-work` | `plan-feature` (Feature Planner) drafts, `review-plan` (fresh reviewers) reviews |
| Build | `implement` | Clean Code Architect or DevOps Automator, per task |
| Review | `review-code` | fresh reviewers; fixes by the builder that owns each file |
| Finish | `finish-work` | main context |
| Any | `investigate` | DeepDive |
| Before a release | `security-scan` | Security Vulnerability Scanner |

## Hand-offs between agents

- Bug: DeepDive (`investigate`) → the builder that owns the file, with the handoff as its brief, or `plan-feature`
  when the fix has several tasks → `review-code`.
- Security: Security Scanner (`security-scan`) → the owner's yes for a sensitive area (`REVIEW.md`) →
  the builder that owns each file → `review-code`.
- Release: `security-scan` → DevOps Automator (version, changelog, sample; `AGENTS.md`, Releasing) → the owner merges it and
  pushes the tag.

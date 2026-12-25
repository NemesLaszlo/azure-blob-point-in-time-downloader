# Review

What every review of a change checks, whoever does it. Each point is a yes-or-no question. A "no" blocks the change,
unless the owner accepts it with the reason recorded.

## Always

1. **Checks.** Do the build (no warnings), the tests and the format check pass, with the counts recorded? For what only
   Azure itself can show, does the report say whether it was run?
2. **The plan.** Does the change do what its plan or issue says, all of it and only that?
3. **Invariants.** Does it leave the hard invariants in `AGENTS.md` alone, or name the owner's decision?
4. **Tests.** Is new behaviour covered by a test that fails without it, and a bug fix by one that reproduced the bug?
5. **Secrets.** No keys, tokens or connection strings with credentials anywhere, exception messages included?
6. **Docs.** Did the help text, `README.md`, `docs/`, the diagrams, the sample and `CHANGELOG.md` move with it?
7. **Dependencies.** Is each new or bumped package needed, free of known advisories, and under a licence that allows
   distribution in an MIT program?
8. **Evidence.** Does every claim in the report point at a test, a capture or a measured number?

## Sensitive areas

On top of those in `.claude/skills/review-code/lenses.md`:

- **Credentials:** `StorageAccess`, and anything that prints an error near it.
- **Version picking:** `VersionPicker`, `BlobLister`. A wrong file is worse than a failed one.
- **Writing files:** `LocalPaths`, `FileDownloader`.
- **Release:** `.github/workflows/`, `Dockerfile`, `Directory.Build.props`, `LICENSE`.

A finding here is never fixed without the owner's yes, and a blocker here is never waived.

## Project lenses

`(correctness)` runs on fable, `(design)` on opus. In a light review and a re-review, fable applies both.

### right-content (correctness)

Applies when: listing, version picking, comparing, downloading or renaming is in the scope. Applies to plans: yes.

Follow one blob from the list to the renamed file. Can the file hold content of another blob, another version or half a
blob, and still count as downloaded or unchanged? Think of a blob that changes, is deleted or gets new headers during the
run, of blobs without an MD5, without a version id, soft-deleted, archived, or of the append and page kind. A wrong file
without an error is a blocker.

### safe-paths (correctness)

Applies when: `LocalPaths`, `DownloadPlan` or `FileDownloader` is in the scope. Applies to plans: yes.

Whoever can write to the container chooses the blob names. Can a name lead out of the destination, replace the file of another
blob, or open a device or a stream, on Windows, Linux or macOS? Do two names that become one path both get noticed?

### unattended (design)

Applies when: output, errors, exit codes or the report are in the scope. Applies to plans: yes.

Nobody watches a nightly job. Does each way to fail end in the right exit code and one line that says what to do? Can a run
look good that downloaded nothing or too little?

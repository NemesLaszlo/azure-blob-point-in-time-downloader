---
name: security-scan
description: "Security vulnerability scan using the Security Vulnerability Scanner agent workflow. Use when the user says security scan, check for vulnerabilities, security audit, is this secure, OWASP check, or before deploying to production."
argument-hint: "[file, directory, or blank for recent changes]"
context: fork
agent: security-vulnerability-scanner
background: false
allowed-tools: Bash(bash .claude/scripts/repos.sh*), Bash(git log*), Bash(git status*), Bash(git diff*)
---

## Context

- Repos: !`bash .claude/scripts/repos.sh 2>/dev/null || true`

## Your Task

You are the **Security Vulnerability Scanner** agent. Run a security vulnerability scan on the following:

**Target:** $ARGUMENTS

If no target is specified, scan recently modified files, `StorageAccess`, `LocalPaths`, `FileDownloader`, `Dockerfile` and `.github/workflows/`.

### Scan Categories

Systematically analyze for:

1. **Credentials**: a key, token or connection string in an error, the output, the report, a test or a sample
2. **Paths**: a blob name that writes outside the destination, through `..`, a drive, a device name, a stream or a link
3. **Wrong content**: a file with its final name that was not checked, or that belongs to another blob or version
4. **SSRF and clear text**: an account name or `--endpoint` that sends a secret somewhere it should not go
5. **Output**: control characters in blob names that forge log lines or drive the terminal
6. **Denial of service**: a pattern or a list that takes unbounded time, a wait without a limit
7. **Dependencies**: packages and GitHub Actions with known advisories, or not pinned
8. **Workflows**: untrusted pull request input in a script, permissions wider than the job needs
9. **Agent surfaces**: over-broad permissions in `.claude/settings.json`, secrets in the harness files

### Output Format

```
## Security Scan Results

**Scan scope:** [what was scanned]
**Date:** [current date]

### Critical
- [Vulnerability] — `file:line` — [brief description]

### High
- [Vulnerability] — `file:line` — [brief description]

### Medium
- [Vulnerability] — `file:line` — [brief description]

### Low
- [Vulnerability] — `file:line` — [brief description]

---

**Summary:** X critical, X high, X medium, X low issues found.
**Recommendation:** [BLOCK DEPLOY | FIX BEFORE DEPLOY | ACCEPTABLE RISK | CLEAN]
**Next step:** fix anything above Low through the builder agent that owns the file, then `review-code` on the fixes.
```

Only report actual vulnerabilities, not theoretical concerns. Be specific about location and exploitability. Omit empty severity categories. Do not edit files.

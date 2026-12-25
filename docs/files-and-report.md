# Files and the report

## What happens to one file

![A blob whose name cannot be a file fails; one that is already in the folder is unchanged; others are downloaded to a partial file, checked and renamed; a wrong MD5 deletes the partial file and keeps the older local file](diagrams/one-file.png)

A file under its final name is always complete. An unfinished one ends in `.blobdl-partial`. If the machine is switched off
during a download, the partial file stays, and the next run starts that file again from its beginning. Finished files are
not downloaded twice.

## How a file is checked

| `check` in the report | Meaning |
|---|---|
| `stored-md5` | The MD5 of the file is the one that Azure has stored with the blob |
| `transfer-checksums` | Azure has no MD5 for this blob. Each part of up to 4 MB arrived with a checksum of its own and matched it |
| `size-and-time` | The file was already there and Azure has no MD5: its size and the time of its last change are those of the blob |

Azure calculates an MD5 only for blobs that were uploaded in one piece. For larger ones, the uploading program has to send
it. AzCopy does so with `--put-md5`, and it makes later runs safer: without an MD5, a local file that was damaged without
changing its size or time goes unnoticed.

MD5 finds damaged files. It is no protection against somebody who forges them on purpose.

Each downloaded file gets the time of the last change of its blob.

## Names

`/` in a blob name separates folders. Some names are allowed in Azure but not on a disk:

| Name | What happens |
|---|---|
| Has `< > : " \| ? * \`, a control character, or a dot or space at the end of a part | On Windows, the character is written as `%` and its code: `10:30.txt` becomes `10%3A30.txt` |
| Is a device name on Windows, such as `con` or `nul.txt` | The first letter is written that way: `%63on` |
| Has an empty, `.` or `..` part, or a NUL character | Fails. It could lead out of the destination folder, or cannot be a name |
| Looks like a short name of Windows, such as `LONGFI~1.TXT` | On Windows, `~` is written as `%7E` |
| Is the same file as another here, because the folder ignores case (`A.txt`, `a.txt`) or the way an accent is stored | The first one is downloaded, the others fail |
| Would be the file of the report | Fails. Give `--report` another path |
| Is also the folder of other blobs (`a` and `a/b`) | `a` fails, `a/b` is downloaded. Download `a` alone with `-p a` |
| Belongs to an empty blob that stands for a folder | Left out |

The report has both the name and the path of each file; without a possible path, there is only the name. `blobdl` asks the destination folder itself whether it ignores case, so
this also works for a Windows or macOS folder in a Linux container. The Docker image and the program for macOS also
compare accents. The programs for Linux and Windows cannot, and print a warning if the folder needs it.

`--dry-run` writes nothing, so it cannot ask the folder and assumes what is usual on the system.

If a folder inside the destination is a link to another place, the files below it fail: nothing is written through links.

## The report

`--report run.json` writes one JSON object, also when files failed or the download was cancelled. A run that ends before it
downloads (exit codes 2 and 3, or cancelled while listing) writes no report, and with exit code 3 the report of an earlier run is gone too.

```json
{
  "formatVersion": 1,
  "tool": "blobdl 1.0.0",
  "source": "https://mystorage.blob.core.windows.net/backups",
  "path": "2026",
  "asOf": "2026-12-22T18:00:00+00:00",
  "destination": "/srv/restore",
  "startedAt": "2026-12-25T20:18:06.02+00:00",
  "finishedAt": "2026-12-25T20:18:06.55+00:00",
  "dryRun": false,
  "completed": true,
  "totals": {
    "files": 2, "downloaded": 1, "unchanged": 0, "failed": 1, "pending": 0,
    "skippedDeleted": 0, "downloadedBytes": 2
  },
  "files": [
    {
      "name": "2026/orders.csv",
      "file": "orders.csv",
      "status": "downloaded",
      "size": 2,
      "lastModified": "2026-12-22T11:00:54+00:00",
      "versionId": "2026-12-22T11:00:54.6464867Z",
      "md5": "LTh6uYQ35fUoqHsDGghiVg==",
      "check": "stored-md5",
      "deletedSince": false
    },
    { "name": "2026/app.log", "file": "app.log", "status": "failed", "error": "It is an append or page blob ..." }
  ],
  "localOnly": ["notes-of-mine.txt"]
}
```

- `status` is `downloaded`, `unchanged`, `failed`, or `pending`: not finished, because of `--dry-run` or a cancelled run.
- `completed` is false after a cancelled run.
- `path` is the value of `-p`.
- `localOnly` lists files in the destination that this run was not about. They are never changed. It is missing for a single blob
  and after a cancelled run.
- Fields without a value are left out. New fields can be added; if one changes its meaning, `formatVersion` goes up.

A few lines of `jq` answer the usual questions:

```bash
jq -r '.files[] | select(.status == "failed") | "\(.name): \(.error)"' run.json
jq -r '.files[] | select(.deletedSince) | .name' run.json
```

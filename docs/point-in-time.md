# Point in time

`--as-of` downloads each blob in the version that was current at that time.

![Five blobs on a time line with a mark at 14:00: a blob written three times comes back as version 2, an unchanged one as version 1, a later one is left out, a deleted one is marked, and an append blob that kept growing fails](diagrams/point-in-time.png)

## Prepare the account

Azure can only give back what it kept. Switch on **blob versioning** before you need it:

```bash
az storage account blob-service-properties update --account-name mystorage --resource-group my-group --enable-versioning true
```

Every overwritten or deleted version is stored and billed until something deletes it, so add a
[lifecycle rule](https://learn.microsoft.com/azure/storage/blobs/lifecycle-management-overview) that removes versions
older than you need. A time before that limit cannot be restored.

## What can come back

| What happened to the blob | With `--as-of` |
|---|---|
| Overwritten later | The older version |
| Not changed since, also from before versioning was on | The blob as it is |
| Written for the first time later | Left out |
| Deleted later | The last version, marked as `deletedSince` |
| Overwritten while versioning was off | Fails for times before that overwrite: Azure did not keep everything |
| Got new metadata later | The older version, when both have the same MD5. Otherwise it fails, because the list looks the same as after an overwrite without versioning. The message names a time at which the older version can be had |
| Was replaced by an asynchronous copy (`Copy Blob`, for example `az storage blob copy start`) | The same as for new metadata, because such a copy keeps the old creation time |
| An append or page blob that was written to later | Fails: Azure makes no versions for such writes |
| The right version was deleted, and soft delete still holds it | Fails: undelete it, then run again |

A failure means exit code 1 and a line on the error output. `blobdl` does not use the next best version instead.

## What Azure does not tell

Some things cannot be seen in the version list. Know them before you rely on a restore.

- **When a blob was deleted.** The list shows that a blob is gone today, but not since when. A blob that was deleted
  *before* the time you ask for comes back too. The summary counts these blobs, the report marks them, and
  `--skip-deleted` leaves them all out. If a blob was deleted and written again, nothing shows the gap between.
- **A detour while versioning was off.** If a blob was overwritten with something else and then again with its old content, that
  looks like new metadata, and you get the old content also for the time between.
- **Versions that were removed for good**, by a person or by a lifecycle rule. If the right version is gone and an older one is
  still there, the older one looks like the right one. If all older ones are gone, the blob looks as if it was written later,
  and it is left out. So do not ask for a time before the limit of your lifecycle rule.
- **Blobs that were deleted while versioning was off.** Without soft delete, they are missing without a trace. With it, `blobdl`
  knows the time of the deletion and tells you to undelete them first. When no blob in the list has a
  version, `blobdl` prints a warning.

## Times

Write the time with its zone: `2026-12-22T18:00:00Z`, or `2026-12-22T19:00:00+01:00`. Without a zone, the same command
would mean another moment on another machine, so `blobdl` refuses it.

Azure lists the time of a version with fractions of a second, but the last change of a blob without a version, or of an append
blob, only to the second. If you ask for the very second of such a change, the blob fails, because nobody can tell which came
first.

## How this was tested

On 2026-12-25, against a storage account in West Europe, with an account key and with Entra ID. The answers of Azure from
that day are recorded in `Blobdl.Tests/Fixtures`, once with versioning on and once with versioning switched off for a while, and
every CI run replays them, because the
[Azurite](https://learn.microsoft.com/azure/storage/common/storage-use-azurite) emulator has no versions. Accounts with a
hierarchical namespace (Data Lake Storage) were not tested.

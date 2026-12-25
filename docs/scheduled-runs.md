# Scheduled runs

`blobdl` runs once and ends, so any scheduler can start it. Three habits make such a job reliable:

- Look at the exit code. Everything but 0 means that somebody should look.
- Use `--quiet`, so that the log has only errors, warnings and the summary.
- Write a `--report`, to know later which version of a file was downloaded and when. A run deletes the old report at its start,
  so a report that is there belongs to a run that got as far as downloading. Still look at `completed` and `totals.failed`.

The local folder is a copy, not a history: a blob that changes in Azure replaces the local file. Files whose blobs were
deleted stay, and the report lists them under `localOnly`.

## cron

```cron
# Every night at 02:15, with one report for each day. flock keeps a second run from starting while the first still works.
15 2 * * * flock -n /tmp/blobdl.lock /usr/local/bin/blobdl -a mystorage -c backups -d /srv/backups --quiet --report /var/log/blobdl/$(date +\%F).json || echo "blobdl failed"
```

Create the folder of the reports first, and let the user of the job write to it. cron has a short `PATH` of its own, so write the full path of the program, and a `%` needs a backslash. cron mails what a job
prints. For the sign-in, use the managed identity of the machine, or set the variable in a file that
only the user of the job can read.

## Windows Task Scheduler

```powershell
$action = New-ScheduledTaskAction -Execute 'C:\Tools\blobdl.exe' `
    -Argument '-a mystorage -c backups -d D:\Backups --quiet --report D:\Logs\blobdl.json'
$trigger = New-ScheduledTaskTrigger -Daily -At 2:15am
$settings = New-ScheduledTaskSettingsSet -MultipleInstances IgnoreNew -StartWhenAvailable
# Without a principal, the task runs only while you are logged on.
$principal = New-ScheduledTaskPrincipal -UserId 'NT AUTHORITY\SYSTEM' -LogonType ServiceAccount
Register-ScheduledTask -TaskName 'Blob download' -Action $action -Trigger $trigger -Settings $settings -Principal $principal
```

The *Last Run Result* column shows the exit code. The system account does not have your `az login`: use the managed identity of
the machine, or set one of the variables for the whole machine.

## Kubernetes

[samples/kubernetes/cronjob.yaml](../samples/kubernetes/cronjob.yaml) is a complete example: a nightly job that downloads
into a volume, runs without rights and with a read-only file system, and signs in with a workload identity or a secret.

```bash
kubectl create secret generic blob-download-sas --from-literal=sas-token='...'   # not for a workload identity
kubectl apply -f samples/kubernetes/cronjob.yaml
kubectl create job --from=cronjob/blob-download blob-download-now   # one run right away
kubectl logs job/blob-download-now
```

A workload identity needs a service account that is
[linked to the identity](https://learn.microsoft.com/azure/aks/workload-identity-deploy-cluster). `concurrencyPolicy` holds
back only the scheduled jobs: do not start one by hand while another runs.

## Docker

The image runs as user 1654, who has no rights on your folders. Give the container your own user, as in the README, or
make the folder writable for 1654. The Azure CLI is not in the image, so `az login` does not help there: use a managed
identity or one of the variables.

## Large containers

The list of files is kept in memory: about 600 MB for a million blobs. For more than that, download folder by folder with
`-p` and `-r`. Two runs at the same time must not write into the same folder.

# Signing in

`blobdl` prints how it signed in, never the secret. It takes the first of these that it finds:

1. `-k` on the command line. It works, but others can read it in the process list and in the shell history.
2. One of these environment variables, with the names that the Azure CLI uses. Two at once are an error.

   | Variable | Value |
   |---|---|
   | `AZURE_STORAGE_CONNECTION_STRING` | The connection string. It has the account name too |
   | `AZURE_STORAGE_KEY` | An account key |
   | `AZURE_STORAGE_SAS_TOKEN` | A SAS token |

3. Microsoft Entra ID. `--auth entra` uses it even with `-k` or when one of the variables is set.

`--auth anonymous` does not sign in at all, for containers that are open to the public.

## Microsoft Entra ID

This is the best choice where it is possible: no secret has to be stored, and access can be taken away from one identity.
The identity needs the role **Storage Blob Data Reader** on the container or the account. *Owner* and *Contributor* do not
include access to the data.

```bash
az role assignment create --role "Storage Blob Data Reader" --assignee someone@example.com \
  --scope "$(az storage account show --name mystorage --query id --output tsv)"
```

A new role can take some minutes to work. `blobdl` tries these in order:

1. a service principal in `AZURE_TENANT_ID`, `AZURE_CLIENT_ID` and `AZURE_CLIENT_SECRET`
2. a workload identity, as in Azure Kubernetes Service
3. the Azure CLI, after `az login`. The Docker image does not have it
4. the managed identity of the machine. For a user-assigned one, set `AZURE_CLIENT_ID`

Without any of them, it takes about half a minute until the error comes, because the search for a managed identity is slow.

## SAS tokens

A SAS token can be limited to a time and a container, which makes it the better choice for handing out access:

| You download | Permissions |
|---|---|
| A single blob | read |
| A folder or a container | read and list |
| Anything with `--as-of` | read and list |

Put the token into the variable, not into `--endpoint`. The account name is still needed, from `-a` or `AZURE_STORAGE_ACCOUNT`.

## Other clouds, custom domains, the emulator

`--endpoint` replaces `https://ACCOUNT.blob.core.windows.net`:

```bash
blobdl --endpoint https://mystorage.blob.core.chinacloudapi.cn -c backups -d ./downloads --auth entra
```

For an account key, add the account name with `-a`. For Azurite, the connection string is the easiest way.

Behind a proxy, set `HTTPS_PROXY`. If the account has a firewall, the machine must be allowed in it.

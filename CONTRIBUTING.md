# Contributing

Bug reports and pull requests are welcome. For anything larger than a small fix, open an issue first, so that we agree
on the change before you spend time on it.

## Building and testing

You need the .NET 10 SDK, and Docker for the emulator tests.

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
```

Point-in-time downloads are tested with recorded answers of Azure. The live tests run the whole program against the Azurite
emulator:

```bash
docker run -d --name blobdl-azurite -p 127.0.0.1:10000:10000 mcr.microsoft.com/azure-storage/azurite:3.38.0 azurite-blob --blobHost 0.0.0.0 --skipApiVersionCheck
BLOBDL_TEST_CONNECTION_STRING="UseDevelopmentStorage=true" dotnet test
```

Remove the emulator afterwards with `docker rm -f blobdl-azurite`. In PowerShell, set the variable first: `$env:BLOBDL_TEST_CONNECTION_STRING = 'UseDevelopmentStorage=true'`.

If you have a storage account with blob versioning on, put its connection string into `BLOBDL_TEST_AZURE_CONNECTION_STRING`. Three
more tests then run against Azure, each in a container of its own that it deletes. They cost less than a cent.

## Pull requests

- Add a test that fails without your change.
- Update the docs, and add a line under *Unreleased* in `CHANGELOG.md` when users will notice the change.
- Never commit an account key, a SAS token or a connection string, not even an expired one.
- `AGENTS.md` lists the things that must not change, such as exit codes. It also describes the Claude Code setup the
  maintainer works with; you do not need it.

Contributions are under the [MIT License](LICENSE), like the project.

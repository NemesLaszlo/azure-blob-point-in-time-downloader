using System.Text.RegularExpressions;
using Azure;
using Azure.Core;
using Azure.Identity;
using Azure.Storage;
using Azure.Storage.Blobs;

namespace Blobdl;

/// <summary>A client for the container, and how it signs in.</summary>
internal sealed partial record StorageAccess(BlobContainerClient Container, string SignIn, bool UsesEntra)
{
    public const string AccountVariable = "AZURE_STORAGE_ACCOUNT";
    public const string KeyVariable = "AZURE_STORAGE_KEY";
    public const string SasVariable = "AZURE_STORAGE_SAS_TOKEN";
    public const string ConnectionStringVariable = "AZURE_STORAGE_CONNECTION_STRING";

    public static StorageAccess Create(Settings settings, Func<string, string?> environment, BlobClientOptions? options = null)
    {
        options ??= new BlobClientOptions();
        options.Retry.Mode = RetryMode.Exponential;
        options.Retry.MaxRetries = 5;

        string? Variable(string name) => environment(name) is { } value && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;

        var account = settings.AccountName ?? Variable(AccountVariable);

        if (settings.Auth == AuthMode.Entra)
            return WithEntra();
        if (settings.Auth == AuthMode.Anonymous)
            return new StorageAccess(new BlobContainerClient(ContainerUri(), options), "without signing in", false);

        // A key on the command line was asked for explicitly, so it wins over the environment.
        if (settings.AccountKey is { Length: > 0 } key)
            return WithKey(key, "with the account key from the command line");

        string[] found = [.. new[] { ConnectionStringVariable, KeyVariable, SasVariable }.Where(name => Variable(name) is not null)];
        if (found.Length > 1)
            throw new RunException($"{string.Join(" and ", found)} are both set. Keep one of them, or use --auth entra.", ExitCode.WrongCommandLine);

        return found.SingleOrDefault() switch
        {
            ConnectionStringVariable => WithConnectionString(Variable(ConnectionStringVariable)!),
            KeyVariable => WithKey(Variable(KeyVariable)!, $"with the account key from {KeyVariable}"),
            SasVariable => WithSas(Variable(SasVariable)!),
            _ => WithEntra(),
        };

        StorageAccess WithEntra()
        {
            var uri = ContainerUri();
            if (uri.Scheme == "http")
            {
                throw new RunException(
                    $"Microsoft Entra ID needs https. For the emulator, set {ConnectionStringVariable} to UseDevelopmentStorage=true.", ExitCode.WrongCommandLine);
            }
            return new(new BlobContainerClient(uri, EntraCredential(Variable("AZURE_CLIENT_ID")), options), "with Microsoft Entra ID", true);
        }

        StorageAccess WithKey(string value, string signIn)
        {
            var uri = ContainerUri();
            if (account is null)
                throw new RunException("An account key needs the account name too: add -a.", ExitCode.WrongCommandLine);
            try
            {
                return new(new BlobContainerClient(uri, new StorageSharedKeyCredential(account, value), options), signIn, false);
            }
            catch (FormatException)
            {
                throw new RunException("The account key is not valid Base64. Copy it again from the portal, under Access keys.", ExitCode.WrongCommandLine);
            }
        }

        StorageAccess WithSas(string token)
        {
            var uri = ContainerUri();
            if (uri.Scheme == "http" && !uri.IsLoopback)
                throw new RunException("A SAS token is a password in the URL. It is not sent over http.", ExitCode.WrongCommandLine);
            if (!token.Contains("sig=", StringComparison.Ordinal))
                throw new RunException($"{SasVariable} is not a SAS token: it has no signature.", ExitCode.WrongCommandLine);
            return new(new BlobContainerClient(uri, new AzureSasCredential(token.TrimStart('?')), options), $"with the SAS token from {SasVariable}", false);
        }

        StorageAccess WithConnectionString(string value)
        {
            if (settings.Endpoint is not null)
                throw new RunException($"--endpoint cannot be used with {ConnectionStringVariable}, which has its own.", ExitCode.WrongCommandLine);
            BlobContainerClient client;
            try
            {
                client = new BlobContainerClient(value, settings.Container, options);
            }
            catch (Exception e) when (e is FormatException or ArgumentException)
            {
                // The original message can quote parts of the connection string.
                throw new RunException($"{ConnectionStringVariable} is not a valid connection string.", ExitCode.WrongCommandLine);
            }
            if (settings.AccountName is { } wanted && !string.Equals(wanted, client.AccountName, StringComparison.OrdinalIgnoreCase))
                throw new RunException($"{ConnectionStringVariable} is for the account '{client.AccountName}', but -a says '{wanted}'.", ExitCode.WrongCommandLine);
            return new(client, $"with {ConnectionStringVariable}", false);
        }

        Uri ContainerUri()
        {
            if (settings.Endpoint is { } endpoint)
                return new Uri($"{endpoint.AbsoluteUri.TrimEnd('/')}/{Uri.EscapeDataString(settings.Container)}");
            if (account is null)
                throw new RunException($"Which storage account? Add -a or set {AccountVariable}.", ExitCode.WrongCommandLine);
            // The name becomes part of the host name, so nothing else may get into it.
            if (!AccountName().IsMatch(account))
                throw new RunException($"'{Text.Printable(account)}' is not a storage account name: 3 to 24 lowercase letters and digits.", ExitCode.WrongCommandLine);
            return new Uri($"https://{account}.blob.core.windows.net/{Uri.EscapeDataString(settings.Container)}");
        }
    }

    /// <summary>
    /// The first of these that is set up signs in. Not DefaultAzureCredential: with Azure.Identity 1.21 and Azure.Core 1.60 it asks
    /// for a managed identity first, and on a machine without one it fails there and never gets to the Azure CLI.
    /// </summary>
    private static ChainedTokenCredential EntraCredential(string? clientId)
    {
        var managedIdentity = new ManagedIdentityCredential(
            clientId is null ? ManagedIdentityId.SystemAssigned : ManagedIdentityId.FromUserAssignedClientId(clientId));
        // Without a shell, as in the Docker image, the credential of the Azure CLI fails in a way that ends the whole chain.
        return OperatingSystem.IsWindows() || File.Exists("/bin/sh")
            ? new(new EnvironmentCredential(), new WorkloadIdentityCredential(), new AzureCliCredential(), managedIdentity)
            : new(new EnvironmentCredential(), new WorkloadIdentityCredential(), managedIdentity);
    }

    [GeneratedRegex("^[a-z0-9]{3,24}$")]
    private static partial Regex AccountName();
}

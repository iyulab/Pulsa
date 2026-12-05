using System.Text.Json;

namespace PulsaAccount;

/// <summary>One external service behind the shared contract.</summary>
public interface IAccountProvider
{
    /// <summary>A short lowercase name, for example <c>notes</c>.</summary>
    string Name { get; }

    /// <summary>Every operation the provider offers, each with its own hints.</summary>
    IReadOnlyList<AccountOperation> Operations { get; }

    /// <summary>
    /// What the call would do, in words a person can check before approving it (recipient, subject, which item) — never a credential.
    /// </summary>
    string Describe(AccountOperation operation, JsonElement input);

    /// <summary>Runs one operation with a credential lent for this call. A failure the service reports comes back as a result.</summary>
    Task<ProviderResult> ExecuteAsync(AccountOperation operation, JsonElement input, AccountCredential credential, CancellationToken cancellationToken);
}

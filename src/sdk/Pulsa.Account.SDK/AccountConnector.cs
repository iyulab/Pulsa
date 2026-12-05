using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PulsaAccount;

/// <summary>
/// Runs a provider's operations for a host: borrows a credential per call, asks the source once more when the service refuses one,
/// and answers "ask first" operations with an <see cref="InputRequest"/> whose state confirms exactly that call.
/// </summary>
public sealed class AccountConnector
{
    private readonly IAccountProvider provider;
    private readonly ICredentialSource credentials;
    private readonly IReadOnlySet<string> askFirst;
    private readonly byte[] stateKey = RandomNumberGenerator.GetBytes(32);

    /// <param name="provider">The service.</param>
    /// <param name="credentials">The host's credential source.</param>
    /// <param name="askFirst">Operations the host's policy marks "ask first". Operations the policy refuses are never called.</param>
    public AccountConnector(IAccountProvider provider, ICredentialSource credentials, IEnumerable<string>? askFirst = null)
    {
        this.provider = provider;
        this.credentials = credentials;
        this.askFirst = new HashSet<string>(askFirst ?? [], StringComparer.Ordinal);
        var unknown = this.askFirst.Where(name => provider.Operations.All(o => o.Name != name)).ToArray();
        if (unknown.Length > 0) throw new ArgumentException($"Unknown operation(s) marked ask first: {string.Join(", ", unknown)}.", nameof(askFirst));
    }

    public IReadOnlyList<AccountOperation> Operations => provider.Operations;

    public async Task<AccountCallResult> CallAsync(AccountCall call, CancellationToken cancellationToken)
    {
        var operation = provider.Operations.FirstOrDefault(o => o.Name == call.Operation);
        if (operation is null) return Invalid($"Unknown operation '{call.Operation}'.");
        if (string.IsNullOrEmpty(call.Account)) return Invalid("An account is required.");
        if (call.Input.ValueKind != JsonValueKind.Object) return Invalid("The input must be a JSON object.");

        if (askFirst.Contains(operation.Name))
        {
            var expected = StateFor(call);
            if (call.ConfirmationState is null)
                return AccountCallResult.InputRequired(new(InputRequestKind.Confirm, provider.Describe(operation, call.Input), null, expected));
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(call.ConfirmationState), Encoding.ASCII.GetBytes(expected)))
                return Invalid("The confirmation was given for a different call.");
        }

        var refused = false;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var lent = await credentials.GetAsync(new(call.Account, operation.Scopes, refused), cancellationToken);
            if (lent.Error is { } sourceError)
                return sourceError.Code == AccountErrorCode.ConsentRequired && sourceError.Url is { } url
                    ? AccountCallResult.InputRequired(new(InputRequestKind.Url, null, url, null))
                    : AccountCallResult.Failed(sourceError);

            var result = await provider.ExecuteAsync(operation, call.Input, lent.Credential!, cancellationToken);
            if (result.CredentialRefused) { refused = true; continue; }
            return result.Error is { } error ? AccountCallResult.Failed(error) : AccountCallResult.Completed(result.Output!.Value);
        }
        return AccountCallResult.Failed(new(AccountErrorCode.NotAuthorised, "The service refused the credential twice.", false));
    }

    private static AccountCallResult Invalid(string message) => AccountCallResult.Failed(new(AccountErrorCode.InvalidRequest, message, false));

    /// <summary>A keyed digest of the operation, the account and the input — an approval cannot be carried to another call.</summary>
    private string StateFor(AccountCall call)
    {
        var text = $"{call.Operation}\n{call.Account}\n{Canonical(call.Input)}";
        return Convert.ToHexString(HMACSHA256.HashData(stateKey, Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>The input with object members in ordinal order, so the same input written differently confirms the same call.</summary>
    private static string Canonical(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(",", element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => JsonSerializer.Serialize(p.Name) + ":" + Canonical(p.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(",", element.EnumerateArray().Select(Canonical)) + "]",
        _ => element.GetRawText(),
    };
}

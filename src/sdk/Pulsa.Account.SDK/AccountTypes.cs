using System.Text.Json;

namespace PulsaAccount;

/// <summary>The four safety hints an operation declares — the same four an MCP tool annotation carries.</summary>
/// <param name="ReadOnly">Changes nothing in the service.</param>
/// <param name="Destructive">May remove or overwrite something the person cannot get back from the service.</param>
/// <param name="Idempotent">Calling it again with the same input changes nothing further.</param>
/// <param name="OpenWorld">Reaches people or systems outside the person's own account.</param>
public sealed record OperationHints(bool ReadOnly, bool Destructive, bool Idempotent, bool OpenWorld)
{
    public static OperationHints Read { get; } = new(ReadOnly: true, Destructive: false, Idempotent: true, OpenWorld: false);
}

/// <summary>One thing a provider can do in its service, declared before it is called.</summary>
/// <param name="Name">Unique within the provider, lowercase with underscores (for example <c>note_delete</c>).</param>
/// <param name="Description">What it does, for a person and a model to read.</param>
/// <param name="InputSchema">A JSON Schema object for the input.</param>
/// <param name="Scopes">The scopes the credential must carry.</param>
/// <param name="Hints">The operation's safety hints.</param>
public sealed record AccountOperation(string Name, string Description, JsonElement InputSchema, IReadOnlyList<string> Scopes, OperationHints Hints);

/// <summary>The closed set of reasons an account call can fail, so a caller can branch without reading text.</summary>
public enum AccountErrorCode
{
    InvalidRequest,
    NotLinked,
    ScopeMissing,
    ConsentRequired,
    NotAuthorised,
    NotFound,
    RateLimited,
    ServiceError,
}

/// <param name="Code">Why the call failed.</param>
/// <param name="Message">For a person to read. Holds no credential and no content of the person's data.</param>
/// <param name="Retryable">Whether the same call may succeed later without the person.</param>
/// <param name="MissingScopes">With <see cref="AccountErrorCode.ScopeMissing"/>: the scopes the credential lacks.</param>
/// <param name="Url">With <see cref="AccountErrorCode.ConsentRequired"/>: where to send the person.</param>
public sealed record AccountError(AccountErrorCode Code, string Message, bool Retryable, IReadOnlyList<string>? MissingScopes = null, Uri? Url = null);

/// <summary>A delegated credential, lent for one call. Its text form never shows the token.</summary>
/// <param name="AccessToken">The token the service takes.</param>
/// <param name="ExpiresAt">When it stops being valid, when known.</param>
public sealed record AccountCredential(string AccessToken, DateTimeOffset? ExpiresAt = null)
{
    public override string ToString() => $"AccountCredential {{ AccessToken = ***, ExpiresAt = {ExpiresAt:O} }}";
}

/// <param name="Account">The account, as the host named it (opaque to the connector).</param>
/// <param name="Scopes">The scopes the operation needs.</param>
/// <param name="Refused">Set when the service refused the credential the source gave last time, so the source refreshes or replaces it.</param>
public sealed record CredentialRequest(string Account, IReadOnlyList<string> Scopes, bool Refused = false);

/// <summary>What a credential source answers: a credential, or why there is none.</summary>
public sealed record CredentialResult
{
    public AccountCredential? Credential { get; private init; }
    public AccountError? Error { get; private init; }

    public static CredentialResult Of(AccountCredential credential) => new() { Credential = credential };
    public static CredentialResult NotLinked() => new() { Error = new(AccountErrorCode.NotLinked, "No credential is linked for this account.", false) };
    public static CredentialResult ScopeMissing(IReadOnlyList<string> missing) =>
        new() { Error = new(AccountErrorCode.ScopeMissing, "The linked credential lacks scopes this operation needs.", false, missing) };
    public static CredentialResult ConsentRequired(Uri url) =>
        new() { Error = new(AccountErrorCode.ConsentRequired, "The person must act before a credential can be given.", false, Url: url) };
}

/// <summary>
/// The host's port the connector borrows credentials from, once per call. It may be backed by an operating system's credential store,
/// an environment bound to an agent, or a remote vault — the contract does not say where it is. Refreshing is its work.
/// </summary>
public interface ICredentialSource
{
    ValueTask<CredentialResult> GetAsync(CredentialRequest request, CancellationToken cancellationToken);
}

/// <param name="Operation">The operation's name.</param>
/// <param name="Account">The account to act as.</param>
/// <param name="Input">The input, matching the operation's schema.</param>
/// <param name="ConfirmationState">The <see cref="InputRequest"/>'s state, when the host asked the person and they approved.</param>
public sealed record AccountCall(string Operation, string Account, JsonElement Input, string? ConfirmationState = null);

public enum InputRequestKind
{
    /// <summary>Ask the person to confirm <see cref="InputRequest.Summary"/>, then call again with <see cref="AccountCall.ConfirmationState"/>.</summary>
    Confirm,
    /// <summary>Send the person to <see cref="InputRequest.Url"/>.</summary>
    Url,
}

/// <param name="Kind">What the host must do.</param>
/// <param name="Summary">With <see cref="InputRequestKind.Confirm"/>: what would happen, in words a person can check.</param>
/// <param name="Url">With <see cref="InputRequestKind.Url"/>: where to send the person.</param>
/// <param name="State">Opaque. Confirms exactly the call it was given for.</param>
public sealed record InputRequest(InputRequestKind Kind, string? Summary, Uri? Url, string? State);

public enum AccountCallStatus
{
    Completed,
    InputRequired,
    Failed,
}

/// <summary>The answer to one call: the output, a request for the person's input, or an error.</summary>
public sealed record AccountCallResult
{
    public AccountCallStatus Status { get; private init; }
    public JsonElement? Output { get; private init; }
    public InputRequest? Request { get; private init; }
    public AccountError? Error { get; private init; }

    public static AccountCallResult Completed(JsonElement output) => new() { Status = AccountCallStatus.Completed, Output = output };
    public static AccountCallResult InputRequired(InputRequest request) => new() { Status = AccountCallStatus.InputRequired, Request = request };
    public static AccountCallResult Failed(AccountError error) => new() { Status = AccountCallStatus.Failed, Error = error };
}

/// <summary>What a provider reports for one execution.</summary>
public sealed record ProviderResult
{
    public JsonElement? Output { get; private init; }
    public AccountError? Error { get; private init; }
    /// <summary>The service refused the credential (for example HTTP 401). The connector asks the source once more.</summary>
    public bool CredentialRefused { get; private init; }

    public static ProviderResult Of(JsonElement output) => new() { Output = output };
    public static ProviderResult Fail(AccountError error) => new() { Error = error };
    public static ProviderResult Unauthorised() => new() { CredentialRefused = true };
}

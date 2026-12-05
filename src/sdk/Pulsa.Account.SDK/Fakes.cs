using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PulsaAccount;

/// <summary>
/// A credential source held in memory, for a host's and a provider's tests: link an account with a token and the scopes it carries.
/// </summary>
public sealed class FakeCredentialSource : ICredentialSource
{
    private readonly ConcurrentDictionary<string, (string Token, string[] Scopes)> linked = new(StringComparer.Ordinal);
    private int issued;

    /// <summary>How many credentials the source has lent.</summary>
    public int Issued => issued;

    /// <summary>When set, an account without a link answers <see cref="AccountErrorCode.ConsentRequired"/> with this address.</summary>
    public Uri? ConsentUrl { get; set; }

    public void Link(string account, string token, params string[] scopes) => linked[account] = (token, scopes);

    public ValueTask<CredentialResult> GetAsync(CredentialRequest request, CancellationToken cancellationToken)
    {
        if (!linked.TryGetValue(request.Account, out var link))
            return ValueTask.FromResult(ConsentUrl is { } url ? CredentialResult.ConsentRequired(url) : CredentialResult.NotLinked());
        var missing = request.Scopes.Except(link.Scopes, StringComparer.Ordinal).ToArray();
        if (missing.Length > 0) return ValueTask.FromResult(CredentialResult.ScopeMissing(missing));
        Interlocked.Increment(ref issued);
        return ValueTask.FromResult(CredentialResult.Of(new AccountCredential(link.Token, DateTimeOffset.UtcNow.AddHours(1))));
    }
}

/// <summary>
/// A notes service held in memory: list, create, delete for good, and share with someone outside the account — one operation per
/// set of hints. It takes one valid token; any other is refused as the service would (HTTP 401).
/// </summary>
public sealed class FakeNotesProvider(string validToken) : IAccountProvider
{
    public const string ReadScope = "notes.read";
    public const string WriteScope = "notes.write";

    private readonly ConcurrentDictionary<string, string> notes = new(StringComparer.Ordinal);
    private int nextId;

    /// <summary>The token the service takes; change it to simulate a revoked or rotated credential.</summary>
    public string ValidToken { get; set; } = validToken;

    /// <summary>Who each note was shared with.</summary>
    public ConcurrentDictionary<string, string> SharedWith { get; } = new(StringComparer.Ordinal);

    public string Name => "notes";

    public IReadOnlyList<AccountOperation> Operations { get; } =
    [
        new("note_list", "List the titles of the person's notes.", Schema("{}"), [ReadScope], OperationHints.Read),
        new("note_create", "Create a note with a title.", Schema("""{"title":{"type":"string"}}""", "title"), [WriteScope],
            new(ReadOnly: false, Destructive: false, Idempotent: false, OpenWorld: false)),
        new("note_delete", "Delete a note for good.", Schema("""{"id":{"type":"string"}}""", "id"), [WriteScope],
            new(ReadOnly: false, Destructive: true, Idempotent: true, OpenWorld: false)),
        new("note_share", "Share a note with someone outside the account.", Schema("""{"id":{"type":"string"},"with":{"type":"string"}}""", "id", "with"), [WriteScope],
            new(ReadOnly: false, Destructive: false, Idempotent: true, OpenWorld: true)),
    ];

    public string Describe(AccountOperation operation, JsonElement input) => operation.Name switch
    {
        "note_delete" => $"Delete note {Text(input, "id")} for good.",
        "note_share" => $"Share note {Text(input, "id")} with {Text(input, "with")}.",
        "note_create" => $"Create a note titled \"{Text(input, "title")}\".",
        _ => operation.Description,
    };

    public Task<ProviderResult> ExecuteAsync(AccountOperation operation, JsonElement input, AccountCredential credential, CancellationToken cancellationToken)
    {
        if (credential.AccessToken != ValidToken) return Task.FromResult(ProviderResult.Unauthorised());
        return Task.FromResult(operation.Name switch
        {
            "note_list" => ProviderResult.Of(Json(new JsonObject { ["titles"] = new JsonArray(notes.Values.Order(StringComparer.Ordinal).Select(t => (JsonNode)t).ToArray()) })),
            "note_create" when Text(input, "title") is { Length: > 0 } title => Create(title),
            "note_delete" when Text(input, "id") is { } id => notes.TryRemove(id, out _) ? ProviderResult.Of(Json(new JsonObject { ["deleted"] = id })) : NotFound(),
            "note_share" when Text(input, "id") is { } id && Text(input, "with") is { Length: > 0 } with =>
                notes.ContainsKey(id) ? Share(id, with) : NotFound(),
            _ => ProviderResult.Fail(new(AccountErrorCode.InvalidRequest, "The input does not fit the operation.", false)),
        });
    }

    private ProviderResult Create(string title)
    {
        var id = $"n{Interlocked.Increment(ref nextId)}";
        notes[id] = title;
        return ProviderResult.Of(Json(new JsonObject { ["id"] = id }));
    }

    private ProviderResult Share(string id, string with)
    {
        SharedWith[id] = with;
        return ProviderResult.Of(Json(new JsonObject { ["shared"] = id }));
    }

    private static ProviderResult NotFound() => ProviderResult.Fail(new(AccountErrorCode.NotFound, "No such note.", false));

    private static string? Text(JsonElement input, string name) =>
        input.ValueKind == JsonValueKind.Object && input.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static JsonElement Json(JsonNode node) => JsonSerializer.SerializeToElement(node);

    private static JsonElement Schema(string properties, params string[] required) =>
        JsonSerializer.SerializeToElement(new JsonObject
        {
            ["type"] = "object",
            ["properties"] = JsonNode.Parse(properties),
            ["required"] = new JsonArray(required.Select(r => (JsonNode)r).ToArray()),
        });
}

using System.Text.Json;
using AwesomeAssertions;
using Xunit;
using PulsaAccount;

namespace Pulsa.Account.SDK.Tests;

public sealed class AccountConnectorTests
{
    private const string Token = "tok-secret-1234";
    private const string Person = "person-1";

    private static JsonElement Input(object value) => JsonSerializer.SerializeToElement(value);

    private static (AccountConnector Connector, FakeNotesProvider Notes, FakeCredentialSource Source) Setup(params string[] askFirst)
    {
        var notes = new FakeNotesProvider(Token);
        var source = new FakeCredentialSource();
        source.Link(Person, Token, FakeNotesProvider.ReadScope, FakeNotesProvider.WriteScope);
        return (new AccountConnector(notes, source, askFirst), notes, source);
    }

    private static async Task<string> CreateNote(AccountConnector connector, string title)
    {
        var created = await connector.CallAsync(new("note_create", Person, Input(new { title })), default);
        created.Status.Should().Be(AccountCallStatus.Completed);
        return created.Output!.Value.GetProperty("id").GetString()!;
    }

    [Fact]
    public void EveryOperation_HasItsOwnHints_SoAPolicyCanReadThem()
    {
        var notes = new FakeNotesProvider(Token);
        var byName = notes.Operations.ToDictionary(o => o.Name, o => o.Hints);
        byName["note_list"].Should().Be(OperationHints.Read);
        byName["note_delete"].Destructive.Should().BeTrue();
        byName["note_share"].OpenWorld.Should().BeTrue();
        byName["note_create"].ReadOnly.Should().BeFalse();
        notes.Operations.Select(o => o.Name).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task AnAllowedOperation_RunsWithACredentialBorrowedForTheCall()
    {
        var (connector, _, source) = Setup();
        await CreateNote(connector, "groceries");

        var listed = await connector.CallAsync(new("note_list", Person, Input(new { })), default);

        listed.Status.Should().Be(AccountCallStatus.Completed);
        listed.Output!.Value.GetProperty("titles")[0].GetString().Should().Be("groceries");
        source.Issued.Should().Be(2); // one credential per call — the connector keeps none
    }

    [Fact]
    public async Task AskFirst_ReturnsInputRequired_WithASummaryAPersonCanCheck_AndDoesNothing()
    {
        var (connector, notes, _) = Setup("note_share");
        var id = await CreateNote(connector, "plan");

        var asked = await connector.CallAsync(new("note_share", Person, Input(new { id, with = "someone@example.org" })), default);

        asked.Status.Should().Be(AccountCallStatus.InputRequired);
        asked.Request!.Kind.Should().Be(InputRequestKind.Confirm);
        asked.Request.Summary.Should().Contain("someone@example.org").And.Contain(id);
        asked.Request.State.Should().NotBeNullOrEmpty();
        notes.SharedWith.Should().BeEmpty();
    }

    [Fact]
    public async Task AnApproval_RunsExactlyTheCallItWasGivenFor()
    {
        var (connector, notes, _) = Setup("note_share");
        var id = await CreateNote(connector, "plan");
        var call = new AccountCall("note_share", Person, Input(new { id, with = "someone@example.org" }));
        var state = (await connector.CallAsync(call, default)).Request!.State;

        var done = await connector.CallAsync(call with { ConfirmationState = state }, default);

        done.Status.Should().Be(AccountCallStatus.Completed);
        notes.SharedWith[id].Should().Be("someone@example.org");
    }

    [Fact]
    public async Task AnApproval_CannotBeCarriedToAnotherRecipient()
    {
        var (connector, notes, _) = Setup("note_share");
        var id = await CreateNote(connector, "plan");
        var state = (await connector.CallAsync(new("note_share", Person, Input(new { id, with = "someone@example.org" })), default)).Request!.State;

        var carried = await connector.CallAsync(new("note_share", Person, Input(new { id, with = "other@example.org" }), state), default);

        carried.Error!.Code.Should().Be(AccountErrorCode.InvalidRequest);
        notes.SharedWith.Should().BeEmpty();
    }

    [Fact]
    public async Task TheSameInputWrittenInAnotherOrder_IsTheSameCall()
    {
        var (connector, notes, _) = Setup("note_share");
        var id = await CreateNote(connector, "plan");
        var state = (await connector.CallAsync(new("note_share", Person, Input(new { id, with = "a@example.org" })), default)).Request!.State;

        var done = await connector.CallAsync(new("note_share", Person, Input(new { with = "a@example.org", id }), state), default);

        done.Status.Should().Be(AccountCallStatus.Completed);
        notes.SharedWith.Should().ContainKey(id);
    }

    [Fact]
    public async Task ARefusedCredential_IsAskedForOnceMore_ThenNotAuthorised()
    {
        var (connector, notes, source) = Setup();
        notes.ValidToken = "rotated"; // the source still lends the old one

        var result = await connector.CallAsync(new("note_list", Person, Input(new { })), default);

        result.Error!.Code.Should().Be(AccountErrorCode.NotAuthorised);
        source.Issued.Should().Be(2);
    }

    [Fact]
    public async Task TheSourcesAnswers_ComeBackAsTheContractSays()
    {
        var notes = new FakeNotesProvider(Token);
        var source = new FakeCredentialSource();
        source.Link("read-only", Token, FakeNotesProvider.ReadScope);
        var connector = new AccountConnector(notes, source);

        var unlinked = await connector.CallAsync(new("note_list", "nobody", Input(new { })), default);
        unlinked.Error!.Code.Should().Be(AccountErrorCode.NotLinked);

        var missing = await connector.CallAsync(new("note_create", "read-only", Input(new { title = "x" })), default);
        missing.Error!.Code.Should().Be(AccountErrorCode.ScopeMissing);
        missing.Error.MissingScopes.Should().Equal(FakeNotesProvider.WriteScope);

        source.ConsentUrl = new Uri("https://consent.example.org/start");
        var consent = await connector.CallAsync(new("note_list", "nobody", Input(new { })), default);
        consent.Status.Should().Be(AccountCallStatus.InputRequired);
        consent.Request!.Kind.Should().Be(InputRequestKind.Url);
        consent.Request.Url.Should().Be(source.ConsentUrl);
    }

    [Fact]
    public async Task NoErrorOrSummary_CarriesTheCredential()
    {
        var (connector, notes, _) = Setup("note_delete");
        notes.ValidToken = "rotated";
        var texts = new List<string?>
        {
            (await connector.CallAsync(new("note_list", Person, Input(new { })), default)).Error!.Message,
            (await connector.CallAsync(new("note_delete", Person, Input(new { id = "n1" })), default)).Request!.Summary,
            (await connector.CallAsync(new("nope", Person, Input(new { })), default)).Error!.Message,
            new AccountCredential(Token).ToString(),
        };
        texts.Should().NotContain(t => t != null && t.Contains(Token));
    }

    [Fact]
    public void MarkingAnUnknownOperation_AskFirst_IsRefusedAtConstruction()
    {
        var act = () => new AccountConnector(new FakeNotesProvider(Token), new FakeCredentialSource(), ["note_sned"]);
        act.Should().Throw<ArgumentException>().WithMessage("*note_sned*");
    }
}

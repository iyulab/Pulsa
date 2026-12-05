# Account connector — contract

An account connector lets an agent act in an external service **as a person who delegated their account to it**: read and
draft mail, read and change a calendar, read and write notes. It is the sibling of the [channel connector](channel-connector.md),
which talks *with* a person. Status: design, pre-1.0 — names and shapes may change.

It does no modelling. Its processing is the service-specific API, the mapping of each operation to its safety hints, the
handling of a credential it never owns, and the "ask first" answer. Its role for a model is that of a tool: an agent decides which
operation to call and with what; the connector itself is deterministic and does the same with or without a model.

## What it is, and is not

- **Is**: a set of operations per service, each declared with its safety hints, behind one contract every service shares. One
  provider package per service.
- **Is not**: where the credential is kept, how a person signs in, what "allowed" means for a person, or which screen asks them.
  Those belong to the host. An account and a person are opaque strings to the connector.
- **Not here**: automating a service that offers no API (signing in with a stored password, scraping). A provider uses the
  service's published API with a delegated credential (OAuth or the service's equivalent).

## Operations and safety hints

A provider declares its operations. Each operation has a name, an input schema, the scopes it needs, and four hints — the same
four an MCP tool annotation carries, so a host can map an operation to a tool one to one:

| Hint | Meaning |
|---|---|
| `readOnly` | Changes nothing in the service. |
| `destructive` | May remove or overwrite something the person cannot get back from the service (deleting for good, overwriting). Moving to a bin is not destructive; emptying it is. |
| `idempotent` | Calling it again with the same input changes nothing further. |
| `openWorld` | Reaches people or systems outside the person's own account (sending mail, inviting someone, posting publicly). |

Operations are split so that each has one set of hints: reading mail, saving a draft, sending, moving to the bin and deleting for
good are five operations, not one with a mode. A host's policy reads the hints; the connector never decides what a person allowed.

## Credentials — the credential source

The connector never holds a credential between calls. For every call it asks the host's **credential source** for one, naming the
account and the scopes the operation needs:

- The source answers with a credential (an access token and when it expires), or with one of: `not_linked` (no credential for that
  account), `scope_missing` (a credential exists without those scopes — the result names them), `consent_required` (the person must
  act, for example sign in again; the result carries the address to send them to).
- The source may live anywhere the host chooses: the operating system's credential store on a desktop, an environment bound to an
  agent, or a remote vault the host reaches over the network. The contract is asynchronous and says nothing about where the source
  is, so a remote source fits the same port.
- Refreshing a token is the source's work. A provider that gets "unauthorised" from the service asks the source once more, telling
  it the credential was refused, and fails with `not_authorised` if the second one is refused too.

A credential never appears in an operation's input or result, an event, a log line or an error message. Providers must redact it
from anything they write; a credential's own text form never shows the token.

## Asking first — `input_required`

A host may mark an operation "ask first" for a person. The connector does not ask anyone; it returns a result the host can turn
into a question and call again:

- A call made without the host's confirmation for an operation the host listed as "ask first" returns
  `{ status: "input_required", request: { kind: "confirm", summary }, state }`. `summary` says what would happen, in words a person
  can check (recipient, subject, which event) and holds no credential. `state` is an opaque string.
- The host asks the person. On approval it calls again with the same input and the `state`, and the operation runs; on a refusal
  it does not call again. A `state` confirms exactly the call it was given for: the same operation, account and input. Any other call
  carrying it is `invalid_request`, so an approval cannot be reused for a different recipient or item.
- When the person must leave to a page (consent, signing in), the result is `{ status: "input_required", request: { kind: "url", url } }`.

This is the shape of the Model Context Protocol's multi-round-trip requests (`input_required`, revision 2026-07-28) and of its URL
elicitation, so an MCP host passes it through unchanged. Which operations are "ask first", "allowed" or "refused" is the host's
policy; a refused operation is refused by the host and never reaches the connector.

## Errors

`{ code, message, retryable }`, a closed set:

- `invalid_request` — the input does not fit the operation. Not retryable.
- `not_linked` · `scope_missing` · `consent_required` — from the credential source (see above). Not retryable without the person.
- `not_authorised` — the service refused the credential twice. Not retryable without the person.
- `not_found` — the item the input names does not exist for this account. Not retryable.
- `rate_limited` — the service asked to slow down. Retryable; `message` may say for how long.
- `service_error` — the service refused or failed for another reason. `retryable` is the provider's judgement.

`message` is for a person to read and holds no credential and no content of the person's data.

## Catalogue entry

A provider is described by one entry a host or a catalogue can read without running it: the service, the operations with their
hints and scopes, the credential kind (OAuth 2.0 and the authorisation server's address), and whether it ships usage guidance as an
Agent Skill (served with the tools through the MCP skills extension, `io.modelcontextprotocol/skills`). The entry is meant to sit
beside an MCP registry `server.json`, not to replace it; the fields that `server.json` already has are not repeated.

## Packaging

| Project | Role |
|---|---|
| `PulsaAccount.SDK` | the contract (operations, hints, credential source, results, errors) and an in-memory fake provider and fake credential source, so a host and the connector's own tests run without an account or a network |

Service providers and an MCP serving process follow in their own packages. A new package starts at version `0.0.1` and is not
listed in the publishing workflow until its maintainers add it.

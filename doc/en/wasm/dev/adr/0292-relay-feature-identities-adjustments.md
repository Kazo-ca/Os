> [Version française](../../../../fr/wasm/dev/adr/0292-relay-feature-identities-adjustments.md)

# ADR 0292: flow identities of a Feature at the relay, adjustments made while implementing ADR 0255

## Status

Accepted on 2026-12-07.

- **Work item:** `feature/28-relay-feature-identities` (`feature/base` series).
- **Adjusts:** [ADR 0255](0255-relay-identities-and-decisions-of-a-feature.md)
  §1 (who checks "reserved for Features"), §2 (the decision API, where records are kept,
  durations, IPv6 and UDP rules, counter, scope, refusal codes) and §3 (who writes to the
  user's journal). The rest of ADR 0255 applies as written, with answers 1 A and 2 A of
  series 15.
- **Decisions:** questions 350 to 359, asked before the code. The maintainer's answer:
  "ok, toutes en A" (all A).

## Context

Comparing ADR 0255 with the code of `feature/base` (`ab2bf0bc`) left ten points open:

- The server only sees the account and the device (token) and the request's `AppId`. It
  cannot know that the app is a Feature.
- The ADR names no API for a Feature to send a decision. It has
  `RealNetworkGrantReconciler` send the identity records again, which assumes the OS
  keeps them too.
- In the `grants` sync domain, the OS reads each record as a `CapabilityGrant`, and
  `ProxyGrantAuthority` as an app's grant: a `Deny` would look like a grant. The server
  creates its database with `EnsureCreated`: a new table does not appear in an existing
  database.
- The `Session` and `ProgramEnd` durations, the "any IPv6 target" rule, UDP, the key of
  the per-identity counter, how the scope compares hosts, the SDK errors and the user's
  journal were not specified.

## Decision

### 1. Who checks "reserved for Features" (350 A)

- The **OS** checks: `AppNetworkGateway` accepts `FlowIdentity` and decisions only from
  an app whose manifest kind is `Feature` (`IsFeature`, set by
  `AppExecutionContextFactory`) and that holds `network.real.access`. Otherwise:
  `UnauthorizedAccessException` ("flow identities are reserved for Features").
- The **server** requires the app's grant (synchronized or `GrantedApps`) before it
  accepts an identity, for a stream as for a record. This is the same trust in the
  device's OS as in ADR 0233.

### 2. Decision API, with no copy in the OS (351 A)

- SDK: `KazoRelayIdentities.DecideAsync(KazoRelayIdentityDecision)` and
  `KazoRelayIdentities.RevokeAsync(identity)`, reserved for Features. The OS sends them
  at once to `POST /api/proxy/grants`, with `ProxyGrantIssueRequest.Identity`.
- The OS keeps no identity decision, and `RealNetworkGrantReconciler` does not touch
  them. The Feature alone keeps its rules: on `4004 IDENTITY_UNDECIDED` (a new server, a
  revoked decision), it sends its "always" rule again without opening a window, or opens
  its window if there is none.
- Without a server, `DecideAsync` throws `KazoRelayException` with `RelayNoServer`, as a
  stream does.

### 3. Where records are kept (352 A)

- The server keeps decisions in the `SyncRecords` table, under the `proxy-identities`
  domain, reserved for the server: the OS can neither pull nor push it (`SyncService`
  does not know it). The schema does not change.
- One record per account, app and identity (`ProxyIdentityStore.RecordIdOf`): the OS user
  is kept in the content but is not part of the key, because a stream carries no user
  (ADR 0028). Each decision or revocation is a new revision. A request equal to the
  latest revision writes nothing.
- `ProxyGrantAuthority` does not read this domain: an identity record never gives an app
  its grant.
- The OS reads decisions and streams back through the server's audit
  (`GET /api/proxy/audit`).

### 4. Durations (353 A)

- `Session` and `ProgramEnd` require a deadline (`ExpiresUtc`). The server caps it at
  24 h after the request. `Always` has none (a deadline sent is ignored).
- A decision whose deadline has passed refuses the stream with `4003 IDENTITY_DENIED`
  (reason "expired"), as ADR 0255 says for an expired decision.

### 5. IPv6 (354 A)

- For a stream with an identity, a literal IPv6 address is refused (`4003`). For a name,
  the relay keeps only the IPv4 answers, and refuses (`4003`) if there are none.

### 6. UDP (355 A)

- Only UDP 53 is refused (`4003`) for a stream with an identity. The rest of UDP follows
  the apps' policy: by default, only port 123 stays open.

### 7. Per-identity counter (356 A)

- The `MaxStreams` counter is kept in memory per device, app and identity, like the
  device's. By default, 2 streams (`Quotas:MaxStreamsPerIdentityDefault`, answer 1 A) and
  the device's idle timeout. The values the Feature sends are capped by the device's.

### 8. Scope (357 A)

- `Scope` is `null` or an empty list for "any target", otherwise at most 64 `host:port`
  entries. The host is compared exactly with the request's, case ignored (a name or an
  IP literal, as the Feature sends it), and so is the port. No wildcards.

### 9. Refusal codes (358 A)

- Close `4003` with `IDENTITY_DENIED`, or `4004` with `IDENTITY_UNDECIDED`, in the
  reason (`ProxyErrorCode.IdentityDenied`, `IdentityUndecided`). The OS turns them into
  `KazoNetworkError.RelayIdentityDenied` and `RelayIdentityUndecided`
  (`ERR_KAZO_RELAY_IDENTITY_DENIED`, `ERR_KAZO_RELAY_IDENTITY_UNDECIDED`). `KazoTcpClient`
  then throws `KazoRelayException`, with `SocketError.AccessDenied`.
- A refused decision record (shape, missing grant) answers `403` with `GRANT_MISSING` or
  `400` with `MALFORMED_REQUEST`.

### 10. The user's journal (359 A)

- Kazo only provides `GET /api/proxy/audit?appId=&identity=` (the app's grant required,
  7 days, at most 1000 entries, newest first) and `KazoRelayAudit.ReadAsync(identity)`
  (Features). Os-x86 writes what it wants to the user's journal. Without `identity=`, the
  route returns the entries of all of the app's identities.

## Consequences

- Contracts: `ProxyStreamRequest.Identity`, `ProxyStreamRoutes.IdentityParameter` and
  `AuditPath`, `ProxyStreamCloseCodes.IdentityDenied` and `IdentityUndecided`,
  `ProxyErrorCode.IdentityDenied` and `IdentityUndecided`,
  `ProxyGrantIssueRequest.Identity/Decision/Scope/Until/ExpiresUtc/Limits`,
  `ProxyIdentityLimits`, `ProxyIdentities` (an identity's shape), `ProxyAuditEntry` and
  `ProxyAuditResponse`.
- Server: `ProxyIdentityStore`, `ProxyGrantIssuer` (identity branch), `ProxyService`
  (check, limits, rules, audit), `ProxyAuditReader`,
  `ProxyRelayPolicy.MaxStreamsPerIdentityDefault`.
- OS: `KazoTcpConnectOptions.FlowIdentity`, `IProxyClient.ReadAuditAsync`,
  `AppNetworkGateway.IsFeature` and `UserId`, `KazoRelayIdentities`, `KazoRelayAudit`,
  two values of `KazoNetworkError`.
- A process in a Web Worker has none of these three calls (nor sockets):
  `NotSupportedException`, like `ConnectTcpAsync`.

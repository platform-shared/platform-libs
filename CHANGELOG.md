# Changelog

All notable changes to the `Platform.Shared.*` libraries are documented here.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project follows [Semantic Versioning](https://semver.org/spec/v2.0.0.html), except that until the platform's first real release a breaking change ships as a minor version, marked **breaking** here.

All packages in this repository are versioned in lockstep (same version number).

## [Unreleased]

### Changed

- **The checks read the workflows too** (actionlint, with shellcheck over their scripts): the release's runs only on a
  merge to `main`, so a mistake in it showed at a release.

## [1.41.0] - 2026-12-23

A vulnerable package fails a repository's restore, as the shared checks always meant; a repository's editor config is
the platform's text. **Breaking**: a repository sets the restore's settings and keeps the editor config's text.

### Fixed

- **A vulnerable package fails a repository's restore** — in a repository that takes the shared checks as the package,
  it never did: NuGet's restore reads no package's props, so the audit's settings in this package's props (its mode,
  its level, a vulnerability as an error) never reached one — the restore warned and the build passed. The same held
  `CentralPackageVersionOverrideEnabled`, read by the restore alone. They are the repository's now, in its
  `Directory.Packages.props`, and the build checks they are there (`PSB0004`). The gate's test took the package's props
  from the source, which a restore reads: its fixtures take them as a repository does now. **Breaking**: a repository
  sets them.

### Added

- **A repository's `.editorconfig` is the platform's text**, the package's `build/editorconfig`: the build names a
  project edited under another (`PSB0005`). An editor reads no package, so each repository keeps the copy, held equal.

### Upgrade notes

- `Directory.Packages.props` sets the restore's settings (the README's "Shared checks" gives the block): `NuGetAudit`
  true, `NuGetAuditMode` all, `NuGetAuditLevel` low, `NU1901`–`NU1904` in `WarningsAsErrors`,
  `CentralPackageVersionOverrideEnabled` false — or every project's build stops at `PSB0004`. A known vulnerability then
  fails the restore, as it should have.
- The repository's root `.editorconfig` is the text of the package's `build/editorconfig` (a nested one too, for the
  projects under it) — or `PSB0005`.

## [1.40.0] - 2026-12-23

The C# style comes with the shared checks; a release waits for the one before it and attests its packages.
**Breaking** for code that breaks the style where no editor config of its repository allowed it.

### Added

- **The C# style in the shared checks** (`Platform.Shared.Build`): a namespace file-scoped and every statement's body in
  braces are errors, in the build and in the format gate alike; `var` where the type is a keyword or plain to see and a
  primary constructor where one can be are suggested; `CA2007` stays off. A repository's editor config held them so
  far, a copy in each. **Breaking** for code that breaks them where no editor config of its repository allowed it.
  Proven on a project that breaks both (`GateTests`).

### Changed

- **A release is a merge to `main`:** the version is `<VersionPrefix>` in `src/Directory.Build.props`, one for every
  package, raised by the pull request from `develop` to `main` with its section here; its merge has the pipeline pack
  the packages, tag the merge `vX.Y.Z`, publish them and make the release page — the tag first: no one moves it, so it
  holds the version to that commit, a run cut short is run again to finish, and a later commit with the same version
  stops. A version tagged on another commit, one not above the last, one without its section or one whose section
  before is not the last release stops it before anything is published — GitHub keeps one pending run of a release and
  drops the one before it for the next, so a release that never ran is run first; the pull request to `main` checks the
  same before its merge (`.github/scripts/release-version.sh`, run by both). Changes come from a feature branch to
  `develop`.

### Security

- **The workflows call every action by its commit**, not by a tag its author could move to other code, its version in
  a comment; Dependabot proposes the next one by a pull request (`.github/dependabot.yml`).
- **Every package carries the attestation of its build** (`actions/attest`, a provenance the release signs with the
  run's own identity, kept by GitHub): that the package is this workflow's build of this commit —
  `gh attestation verify <the package's file> --owner platform-shared`.

### Upgrade notes

- The C# style comes with the shared checks: a repository's editor config may drop the same settings and keep the
  editor's alone — the indent, the line ends, the charset, the whitespace. A value it still sets wins over the
  package's, as an editor config's does over a global one's.

## [1.39.2] - 2026-12-19

The .NET security servicing release 10.0.16. A process takes the version as it is.

### Security

- **The .NET packages on the security servicing release 10.0.16** (from 10.0.15; CVE-2026-128145, a denial of
  service), and `Microsoft.Bcl.Cryptography` pinned at 10.0.16 (`Platform.Shared.Security`, `Platform.Shared.Bff`): the
  JWT bearer authentication pulls it through `Microsoft.IdentityModel`, whose newest release still names the vulnerable
  10.0.2. Both packages now depend on the patched version themselves, so a process that takes them gets it without a pin
  of its own. The libraries build with the SDK 10.0.405 (its runtime 10.0.16). Nothing changes for a caller.

## [1.39.1] - 2026-12-08

A client that goes away while a process answers it with an error is a closed request, not a failure of the process. A
process takes the version as it is.

### Fixed

- **A client gone while its error answer is written is a closed request, not a failure** (`Platform.Shared.Web`,
  `GlobalExceptionHandler`): the handler wrote the answer with the request's token, so a client that went away while
  it was answered — a proxy in front stopping at a body limit of its own as this process refused the same body — made
  the write throw, and the framework took that for the handler failing: two Errors with a stack and a request line
  "responded 500" for a refusal the client had already been given by the proxy. It is a 499 now, its refusal the
  Warning it always was, the client's going a Debug line.

## [1.39.0] - 2026-12-08

A process's spans and metrics go to the receiver its environment names: a request shows as a trace of its steps — its
outgoing calls, its database commands, the messages it sent and their consumption — and the process's load as its
metrics; a probe and a background poll leave no trace. **Breaking**: a process drops its own reference to
OpenTelemetry's hosting package; the upgrade notes say what else changes.

### Added

- **A process's spans and metrics, shipped to the receiver its environment names** (`Platform.Shared.Web`,
  `AddPlatformWeb`; `TelemetryOptions`): every request is a trace — a probe (`/health`, `/ready`) none —, with its
  outgoing HTTP calls as spans of it; the database's commands (`Platform.Shared.Infrastructure`,
  `AddPlatformDbContext`, Npgsql's own instrumentation) and the bus's sends and consumes are spans of the work that ran
  them; a call or a command made outside any work — a background poll: the outbox's delivery, the scheduler's check-in,
  a log sink's batch — is no trace. The meters: the runtime's (processor time, memory, the collector, the thread pool),
  the requests', Kestrel's connections', the outgoing calls', the database's connections and commands, the bus's
  messages. Both go over OTLP/HTTP to `Telemetry:Endpoint` — a base address, each signal's path appended
  (`/v1/traces`, `/v1/metrics`) — the metrics as deltas once a minute; the spans name the process as its logs do
  (`Application`). Without the key nothing is shipped; a value that is no absolute http or https address stops the
  start, naming the key.

### Changed

- **The bus samples no send by itself** (`Platform.Shared.Messaging`): it recorded every send and consume, whatever
  started it, because a request's activity was recorded by no one; a process's web tracing records the request now, and
  the bus's spans follow the work that started them — so a probe's, or a poll's, are none. OpenTelemetry's packages
  1.21.0, past 1.19.1.

### Upgrade notes

- **`Telemetry:Endpoint`**, the deployment's environment: the OTLP/HTTP receiver's base address (Seq's is
  `http://<seq>/ingest/otlp`). A process without it ships nothing, as before.
- **A process's own reference to `OpenTelemetry.Extensions.Hosting` goes:** the libraries bring it, at 1.21.0; a
  process pinning an older version fails its restore with a downgrade.
- **A trace across the broker continues from recorded work:** a request a process's web tracing records, a consumed
  message, a job's run. A host without the web half that publishes inside an activity of its own records that activity
  (its source registered with OpenTelemetry) — an unrecorded one no longer carries its trace to the consumer.

## [1.38.1] - 2026-12-03

The API document fixed in two more places: a type met only where it may be null keeps its description, and a JSON value
of any shape stays where its member is. A process takes the version as it is.

### Fixed

- **A type met only where it may be null keeps its description in the API document** (`Platform.Shared.Web`): an
  enum the document meets only as a member that may be null the framework builds from `Nullable<T>`, whose comments it
  does not look up — its schema stood undescribed, which the document's checks refuse. It carries `T`'s own description.
- **A JSON value of any shape stays where its member is** (`Platform.Shared.Web`): a `JsonElement` member the
  framework made a schema of its own, `JsonElement` — an empty one, saying nothing, and undescribed, which the
  document's checks refuse. It is no schema of its own now: the member holds it, with the member's description.

## [1.38.0] - 2026-12-03

The platform's own error codes are constants, so a route names in its API document the platform's codes it may answer
beside its own. Not breaking: a process takes the version as it is.

### Added

- **The platform's error codes are constants** (`Platform.Shared.Kernel`, `PlatformErrorCodes`): every `errorCode` the
  platform answers by itself — `General.Validation`, `General.ConcurrencyConflict`, `General.Conflict`,
  `General.UpstreamFailure` and the rest — each described by when it comes. A route names those it may answer beside its
  own in its API document (`ProducesError(StatusCodes.Status409Conflict, OrderErrors.Taken,
  PlatformErrorCodes.ConcurrencyConflict)`), and a test asserts an answer by them; the codes lived as literals inside the
  libraries, which a process could not name. The platform's own answers take them from there; the values are the same.

## [1.37.1] - 2026-12-03

The API document fixed in two places: a member that may be null is described where every member is, and a
backend-for-frontend reads a service's document under the service's address, its path included. A process takes the
version as it is.

### Fixed

- **A member that may be null keeps its description in the API document** (`Platform.Shared.Web`): a member of another
  schema — a record, an enum — that may be null the framework writes as a choice of null and a reference to that schema,
  and puts the member's comment beside the reference inside the choice; the member itself stood undescribed, which the
  document's checks refuse and a client's generator leaves out. The platform describes it at the member, as every other.
- **A BFF reads a service's document under its address's path** (`Platform.Shared.Bff`): the document of a service
  whose address has a path (`http://gateway/catalog`) was read from the host's root (`http://gateway/openapi/v1.json`),
  while the proxy sends the service's requests under that path: it read another document, or none, and the BFF's failed.
  It is read where the proxy calls the service: `http://gateway/catalog/openapi/v1.json`.

## [1.37.0] - 2026-12-03

A process's API document is described from its own comments and held to one form — every operation named, tagged,
summed up, its values described and its error answers naming their codes; who may call it, its lists' bounds and every
schema stated — and read on a page the process serves itself, sending nothing outward. A backend-for-frontend's
document names what its app calls, so its page calls it as the app does. **Breaking**: the upgrade notes say what a
process changes.

### Added

- **A BFF's API document names what its app calls** (`Platform.Shared.Bff`): beside the BFF's own routes, every
  operation its proxy carries, read from the document of the service behind it whenever the BFF's is generated, under
  the path the app calls (`/api/orders/{id}` for the service's `/orders/{id}`) — a catch-all route with a prefix removed
  carries every operation under the rest of its path, a route whose path a pattern sets the operation of that pattern
  alone. Each asks for the session's cookie, under `/api` the CSRF header too — never the service's bearer token, which
  the browser never holds — and names the answers the BFF gives on the way: 401; under `/api` 403
  `Bff.CsrfHeaderMissing`; an admin app's 403; 429 where a limiter counts it; 502; 503. The schemas and the tags it uses
  come with it. From the document's page, on the BFF's own host, every operation is called as the app calls it, with the
  browser's session. A service whose document cannot be read, an operation id the document holds already, a schema or a tag of
  one name and another content fail it, naming them.
- **An error answer and the API limiter's reach for operations a package adds** (`Platform.Shared.Web`):
  `ApiDocumentErrors.AddErrorAnswer(operation, document, status, codes…)` — the platform's problem naming its codes, as
  every error answer of the document; `CountsAnApiRequest(method, path)` — whether the API's limiter counts a request;
  `OpenApiExtensions.DocumentPath` — where a process publishes its document.
- **The platform's types described in a process's API document** (`Platform.Shared.Build`): where ASP.NET Core's
  generator of XML comments runs, the shared checks give it the documentation of the `Platform.Shared.*` packages — the
  generator reads its project references' by itself, never a package's — so the platform's problem, its pages and the
  probes' reports keep their descriptions once the process registers its document.
- **The platform's routes named and described in the API document** (`Platform.Shared.Web`, `Platform.Shared.Bff`):
  `/health`, `/ready` and `/version` are `GetLiveness`, `GetReadiness` and `GetVersion` under the tag `Platform`; a
  BFF's sign-in routes are `SignIn`, `CompleteSignIn`, `SignOut` and `CompleteSignOut` under `Sign-in`; each with a
  summary and a description, and both tags described in the document (`PlatformApiTags`).

### Changed

- **The process registers its API document, so its own comments describe it** (`Platform.Shared.Web`, **breaking**):
  `AddPlatformOpenApi()` gives way to `UsePlatformDocument()` on the options the process passes to its own
  `builder.Services.AddOpenApi(options => options.UsePlatformDocument())`. ASP.NET Core's generator of XML comments
  describes a document only from a call to `AddOpenApi` in the project it compiles; with the call inside the libraries,
  no comment of a process — a handler's summary, remarks and parameters, a record's summary and members — ever reached
  its document.
- **A schema's name in one form** (`Platform.Shared.Web`): a type's own name without the `Dto` suffix a service's
  answers carry (`Order`, `CursorPageOfOrder`), where the documents named `…Dto` beside bare names; a query's
  `EnumName<T>` refers to `T`'s schema, where it was a copy of its own (`EnumNameOfOrderStatus` beside
  `OrderStatus`). Two types of one name would merge into one schema: the document fails instead, naming both.
- **The document says whose it is** (`Platform.Shared.Web`): `UsePlatformDocument(title, description, tags)` — the
  process's name for a reader and what its API serves (the document's `info`, its version the process's build, where it
  said the assembly's name and 1.0.0), and its own tags, each with what it holds (the platform describes its own).
- **A registry's page names every member required** (`Platform.Shared.Web`): `PageResult<T>` is a positional record —
  the page's counts and flags members of its own, not computed properties — so the document lists each as required, as
  the platform always writes it; a client's type took every one as optional. The JSON is the same.
- **An error answer names its codes** (`Platform.Shared.Web`): `ProducesError(status, codes…)` declares a route's
  refusal with the `errorCode` values it carries, and the API document lists them on that answer — an `x-error-codes`
  extension for a client's generator and a line of its description — beside the codes the platform gives any route by
  its status (400 `General.Validation` and `General.BadRequest`, 401 `General.Unauthorized`, 403 `General.Forbidden`, 413,
  415, 429, 503 theirs). A client branches on a code where it can happen; the documents named statuses only.
- **A list's parameters described once** (`Platform.Shared.Web`): `limit`, `before`, `after`, `sort`, `page`, `pageSize`
  and `q`, on whichever route takes them, are described in the API document and bounded by `ListLimits` (`limit` and
  `pageSize` 1 to 100, `page` from 1, `q` 3 to 100 characters) — the platform's contract of lists; a handler's own
  `param` comment stays. On .NET 10 a record taken `[AsParameters]` could not say it: its members' comments reach no
  parameter, and a validation attribute on one fails the whole document.
- **Who may call an operation, in the API document** (`Platform.Shared.Web`, `Platform.Shared.Bff`): every way a caller
  proves itself is a security scheme of the document — a bearer token wherever the process registers ASP.NET Core's
  `Bearer` scheme, a BFF's session cookie and its `X-CSRF` header (`PlatformApiSecurity`, which a package registers for
  a way of its own) — and an operation that requires a caller, by the policy the authorization middleware applies to
  it, asks for them; one anyone may call asks for none. Scopes stay unnamed: OpenAPI lists them only for OAuth's
  schemes — an admin's route shows by its path and its 403.
- **Scalar reads the API document, not Swagger UI** (`Platform.Shared.Web`): `MapPlatformOpenApi` maps Scalar's page at
  `/scalar/v1` (anonymous, where the deployment publishes the document), its assets served by the process and nothing
  sent outward — its telemetry, on by default, its AI agent, its MCP integration and its button to the vendor's hosted
  client are off. `Swashbuckle.AspNetCore`, used for the page alone, is gone with what it brought (its generator too).
- **A handler describes its operation's values, not the services it takes** (`Platform.Shared.Build`): a parameter a
  member's description leaves out (CS1573) is an error only where an undescribed member is — in a project that ships as
  a package (`PlatformPublicApi`). Elsewhere a description says what the name and the types do not: a handler's names
  the values a client sends — a route's, a query's, the body — never the `HttpContext`, the sender or the token it takes
  beside them.
- **The platform's types describe every member in a document; a readiness check's status is a type of the platform's**
  (`Platform.Shared.Kernel`, `Platform.Shared.Web`, **breaking**): a feed's page (`CursorPage<T>` — its items, its
  cursors and `hasMore`), a registry's (`OffsetPage<T>`), `ReadinessReport` and `ReadinessCheck` describe each member,
  where a member was named in its type's text and the document wrote it as a C# signature (`string?
  CursorPage<T>.NextCursor`); `ReadinessCheck.Status` is `ReadinessCheckStatus` (`Healthy`, `Degraded`, `Unhealthy`), not
  the framework's `HealthStatus`, whose type no document could describe. The JSON is the same.
- **The API document's checks hold every document to one form** (`Platform.Shared.Testing`):
  `ApiDocumentChecks.ProblemsOf` names, beside the answers' shape, a document whose `info` lacks its title, version or
  description; a tag not described; an operation not under one tag, without an operation id of its own in PascalCase or
  without a summary — a phrase of one line, at most 80 characters, a capital first, no final period — or with a
  parameter or a request body not described; an error answer naming no code, or a code not `Area.Reason`; an operation
  answering 401 that names no security requirement; a schema not named as a type in PascalCase without `Dto`, or it or a
  member of it not described; a description only repeating its name, or naming a member by the C# signature a comment's
  `see cref` becomes in the document. A process's test of its document holds it to them with the version it moves to.
- **`MissingAnswers` names the codes a route may answer** (`Platform.Shared.Testing`, **breaking**): an operation's
  expected refusals are its codes under their statuses (`(404, OrderErrors.NotFound)`), where they were statuses alone.
- **A body of bytes described in the API document** (`Platform.Shared.Web`): the framework names the schema of a stream
  or a form's file (`Stream`, `IFormFile` — a `string` of format `binary`) as a type of its own, which no comment of the
  process can describe; the platform describes it, so a process answering a file (an image) keeps the document's form.

### Upgrade notes

- A process replaces `builder.Services.AddPlatformOpenApi()` with
  `builder.Services.AddOpenApi(options => options.UsePlatformDocument(title, description, tags))` — its name, what its
  API serves and its tags' descriptions — and references `Microsoft.AspNetCore.OpenApi`
  directly — the package carries the generator, which does not flow through a package's dependencies. The generator
  reads only internal and public members: a handler that is to describe its operation is internal, not private. The
  document's address and its content are otherwise the same.
- The probes and the version are tagged `Platform` (were `Health` and `Version`), a BFF's sign-in routes `Sign-in` (were
  untagged), and each has an operation id: a process's own route takes none of `GetLiveness`, `GetReadiness`,
  `GetVersion`, `SignIn`, `CompleteSignIn`, `SignOut`, `CompleteSignOut` — an endpoint's name is unique in a process,
  and ASP.NET Core refuses a second at start.
- A client's generated types change names with the schemas (`OrderDto` → `Order`); a process whose two
  answered types share a name once the suffix is off (`Item` and `ItemDto`) renames one — its document fails until then.
- `PageResult<T>` is made by `PageResult<T>.Create` as before; an object initializer of its members no longer compiles.
- A route declares its domain's refusals with `ProducesError(status, codes…)` — the codes its handler and domain may
  answer, as constants — where it declared `ProducesProblem(status)`; `ProducesProblem` still declares a status without
  naming its codes.
- The document's page moves from `/swagger` to `/scalar/v1`: a process's list of its anonymous routes names the page,
  `/scalar/{documentName?}`, and its files — `/scalar/scalar.js`, `/scalar/scalar.aspnetcore.js`,
  `/scalar/favicon.svg` — where it named the document only.
- Code that makes or reads a `ReadinessCheck` — an operations overview's checks, a test's expected report — names
  `ReadinessCheckStatus` where it named `HealthStatus`; what a probe writes is the same.
- A process's test of its document (`ProblemsOf(document).ShouldBeNone()`) fails until the document keeps the platform's
  form: each handler internal and described (`<summary>` its operation's summary, `<remarks>` its description, `<param>`
  each value of a route, a query or the body), each route named (`WithName(nameof(handler))`) and under one tag the
  process describes, each refusal declared with its codes (`ProducesError`), each record it answers or takes described
  (`<summary>`, a `<param>` of each member of a positional record, a `<summary>` of each property of another), a member a
  comment names written `<c>`, not `<see cref>`.
- `MissingAnswers` takes `IReadOnlyDictionary<string, (int Status, string Code)[]>`: a process's expected refusals name
  their codes' constants.
- A BFF's document reads the documents of the services its proxy carries whenever it is generated: a BFF's test that
  reads its document serves one from each proxied service's stand-in (an empty `paths` where it proxies nothing a
  document names), or the document fails; a deployment that publishes a BFF's document publishes its services' too.
- A BFF's document holds each proxied operation under the path the app calls: a check that compares the documents of
  several processes sees it under its service's path and the BFF's.

## [1.36.0] - 2026-12-02

A caller's account id is read by one rule wherever the libraries need it, the slow requests' threshold is checked by one
rule, the HTTP client factory's lines start at Warning, and a process's keys sort in the order it made them — within one
millisecond too. Not breaking: the upgrade notes say what a caller may notice.

### Added

- **`TokenSubject.Of(principal)`** (`Platform.Shared.Kernel`): the one reading of a caller's account id — its token's
  subject, under `sub` or the name a handler that maps inbound claims gives it (`ClaimTypes.NameIdentifier`). The
  caller's context, the log lines' `UserId`, the limits kept per account and a BFF's sign-in read it there; each kept a
  copy of the rule.
- **`SlowRequestOptions.IsValid` and `SlowRequestOptions.ThresholdNotPositive`** (`Platform.Shared.Kernel`): the
  section's rule — a positive threshold — and the failure a start stops with, which both registrations of the section
  (the web half, the MediatR pipeline) check; each wrote it apart.

### Changed

- **`GuidV7.NewGuid()` keeps the order it makes keys in — within one millisecond too:** the 12 bits after the time count
  the process's keys of that millisecond (RFC 9562's monotonic counter, from a random start), where .NET's
  `Guid.CreateVersion7()` put random bits, so keys made within one millisecond sorted by chance — a feed read by key
  ("newest first") and a test that made keys in a row could see them out of order. Keys of two processes made within
  one millisecond are still in no order between them. `GuidV7.NewGuid(timestamp)` stays .NET's.
- **The client factory's lines start at Warning** (`UsePlatformSerilog`): `System.Net.Http.HttpClient` wrote four lines at
  Information for every outgoing request — a BFF's to its identity provider, a service's to its email provider — the
  address among them. Unless `Logging:LogLevel` names it, it starts at Warning, as `Microsoft.AspNetCore` and
  `Microsoft.EntityFrameworkCore` do.

### Upgrade notes

- A process's outgoing HTTP requests no longer leave the client factory's Information lines; a deployment that wants
  them names `System.Net.Http.HttpClient` in `Logging:LogLevel`.
- A process that reads a caller's account id from a principal itself reads it with `TokenSubject.Of`: the platform's rule,
  either name of the subject.
- Keys made by `GuidV7.NewGuid()` within one millisecond now sort in the order they were made; a key made by .NET's
  `Guid.CreateVersion7()` keeps random bits there — code that needs the order makes its keys by `GuidV7`.

## [1.35.0] - 2026-12-02

Every run of a scheduled job is a trace of its own, its end written at Information, so whether a job ran shows in a
server's log. Every public type and member of the libraries is described — what it is for and how it is used — and the
shared checks hold a package to it. A request with no client address is an error rather than a budget every such request
shares, the API document's check takes an image as a body, a key a client made up is never named in an error, two nulls
are equal, and a database failure is written once, by the work's host. **Breaking** for a test host whose anonymous
requests reach `/api` (it sets an address), a test that kept the image's answer as an exception, a log level set for
the scheduler's old category, and a reader of the two names that are gone: the upgrade notes list each step.

### Added

- **`FakeServer`** (`Platform.Shared.Testing`): a test's stand-in for a server on a free port of the loopback, logging
  nothing of its own — a subclass maps its routes, `StartAsync` builds, maps, starts it and reads its address, which a
  test's stand-ins each repeated; `FakeIdentityServer` is one.
- **`ClientNetworks.OfRequest(HttpContext)`**: the network of a request's client, an error when the connection names no
  address — the one rule of every limit and lock kept per client network, which a service kept a copy of.
- **`ApiDocumentChecks.MissingAnswers(document, expected)`** (`Platform.Shared.Testing`): the answers each operation —
  named by its method and path as the document writes them — was expected to declare and does not, one line each
  (`PUT /items/{id}: no 409`); a service's test of the refusals its domain may answer, which each service kept a copy of.
- **A package's public API described whole** (`Platform.Shared.Build`): a project that ships as a package says so —
  `<PlatformPublicApi>true</PlatformPublicApi>` — and an undescribed public type or member of it is then an error
  (CS1591); in any other project a missing description stays none. Every library sets it.

### Changed

- **The API document's check takes a success of any media type as a body** (`ApiDocumentChecks.ProblemsOf`): a JSON body
  must still be a named type, a body of another type (an image) is its own type; before, it read the JSON body only and
  called an image "a success that names no body".
- **EF Core's lines of a failed command and a failed save come at Debug** (`UsePlatformNpgsql`: `CommandError`,
  `SaveChangesFailed`): a failure is an exception the work's host writes once, with its stack — the HTTP error handler,
  the bus, the scheduler — so EF Core's own Error lines only repeated a fault, and called a write a unique index refuses
  (a race the platform answers as a conflict, 409) an error.
- **Every run of a scheduled job is a trace of its own** (`AddPlatformScheduler`): Quartz's activity source, which starts
  a span around each run, is registered with OpenTelemetry — without a listener it started none, so a run's lines carried
  no trace id and an event it published began a trace unrelated to the run. It covers every job on the scheduler, a
  library's too (the token pruning of an identity provider).
- **A run's end is logged at Information**, with its duration — at Debug it never reached a server's log, so whether a job
  ran did not show at all; its start stays at Debug, a failure at Error. The lines come from a job execution middleware
  (`JobLoggingMiddleware`) that wraps each run inside its span — a listener is told of a run outside it — so they carry
  the run's trace too.
- **Every public type and member of the libraries is described** — what it is for, how it is used, and what its signature
  does not say (what it throws, what null means, a unit) — in the documentation file each package carries, which an IDE
  shows; a description that only repeated a name now says what it means, a long one is cut to its facts.

### Removed

- **`WebServiceCollectionExtensions.ForwardedHeadersSection`**: an alias of `TrustedProxiesOptions.SectionName` that
  nothing read.

### Fixed

- **Two nulls are equal under `==`** (`Entity<TId>`, `ValueObject`): the operator answered false whenever either side
  was null, so `x == null` was false for an absent `x` and a check for "none" silently failed; now two nulls are equal
  and `!=` follows, as everywhere in .NET.
- **A key the client made up is never named in a binding error** (`BindingErrors`, the HTTP error handler): past a
  dictionary in the request's body its JSON path went on with the client's own keys (`labels['made-up key']`), which the
  error answer named and the rejection's log line wrote; the field now stops at the property that holds them
  (`labels`), the body's type read from the endpoint the failure came from. A free JSON value already stopped there.
- **`ISoftDeletable` no longer promises a query filter**: its description said the platform hides a removed row from
  reads, which the platform never did — the filter is the service's own, in its mapping, as it always was.

### Upgrade notes

- The bound of an auditable entity's "who" moved to the interface that defines it: `IAuditable.ActorMaxLength` (it was
  `PlatformMapping.AuditActorMaxLength`, now gone); the value is the same, 100.
- `WebServiceCollectionExtensions.ForwardedHeadersSection` is gone: `TrustedProxiesOptions.SectionName` names the section.
- A repository whose project ships as a package sets `<PlatformPublicApi>true</PlatformPublicApi>` in it and describes
  its public API: the build then refuses an undescribed public type or member. A project that does not set it builds as
  before.
- A database failure no longer writes EF Core's `CommandError` and `SaveChangesFailed` lines at Error — the host's line
  of the failure, with its stack, is the one to look for; a log query that counted those events counts the host's line.
- **An API request without a client address is an error** (`AddPlatformRateLimiting`): an anonymous request to `/api`
  was counted under one key every such request shared, so they used each other's budget up; now its limit is kept per
  client network or it fails, as a lockout per network does. A host on Kestrel always has an address; a test host whose
  anonymous requests reach `/api` sets one (`AddPlatformTestRemoteAddress`), or they answer 500.
- `ApiDocumentChecks.ProblemsOf` no longer names a success whose body is not JSON: a test that kept such a line as a
  known exception — or asserted it was there — fails until it drops it. A test's own copy of "the statuses an operation
  answers" goes for `MissingAnswers`.
- A service with scheduled jobs writes a line at Information each run (`Job {Job} finished in {ElapsedMs}ms`), under the
  category `Platform.Shared.Infrastructure.Scheduling.JobLoggingMiddleware` (it was `…JobLoggingListener`): a level set
  for the old category in `Logging:LogLevel` names the new one.
- `Platform.Shared.Infrastructure` depends on `OpenTelemetry.Extensions.Hosting` (the version the messaging package
  already brings), and `AddPlatformScheduler` registers OpenTelemetry's tracing.

## [1.34.0] - 2026-12-01

An endpoint's answer is typed, and the API document names every answer — the success's type and each error as the
platform's problem — so a client's types come from it as they are. A backend-for-frontend may ask for a new sign-in each
time, cap a session, let only a person renew its idle time and end a hub's connection with its session. A number travels
as a number on every channel, a registry is read by page down to 100 000 rows, a client without a session is counted by
its network, and what a process shows a developer is its deployment's setting. **Breaking** for every service (the
answer's types, a number in quotes, the document's and the stacks' settings, the cache's flag, a scheduler's name) and
for a backend-for-frontend (a session's start; reading a session renews nothing): the upgrade notes list each step.

### Added

- **An application may sign in anew each time** (`Platform.Shared.Bff`, `BffApplication.SignsInAnewEachTime`): its
  sign-in asks the identity provider for a sign-in made anew (`prompt=login`) — the person's own step, never a sign-in the
  provider already holds — and refuses one whose identity token says it was made before the sign-in started
  (`auth_time`, within the platform's clock skew), which the provider's client does not check by itself: the app's root
  names it `Bff.SignInFailed`.
- **A session's cap, and an idle time only a person renews** (`Platform.Shared.Bff`): `Bff:SessionAbsoluteExpiration`
  caps a session from its sign-in, however it is used (none by default); a request renews the idle time
  (`Bff:SessionSlidingExpiration`) only when it is the person's — not one the app marks as its own (`X-Background: 1`,
  `BffRequests.BackgroundHeader`: a refresh on a timer, the hub's negotiation), not a hub's connection, not a token's
  refresh. Reading a session (`ISessionStore.GetAsync`) renews nothing; `ISessionStore.RenewAsync` does, never past the
  cap. A session names when it began (`BffSession.SignedInAtUtc`).
- **A hub's connection ends with its session** (`Platform.Shared.Bff`), in an application with a session cap: a proxied
  connection, checked at its start only, is aborted once its session is gone — capped, idle or ended — checked every
  `Bff:SessionCheckInterval` (a minute). A connection is told from a request by the server's own features (an HTTP/1.1
  upgrade, an HTTP/2 extended CONNECT, `BffRequests.IsAConnection`): the proxy takes it without the WebSocket middleware,
  under which `HttpContext.WebSockets` says false.
- **The API document names every answer** (`Platform.Shared.Web`, `AddPlatformOpenApi`): each error answer is the
  platform's problem — `PlatformProblemDetails` and its entries, `ProblemError`, each a schema of its own — both those a
  route declares (`ProducesProblem`) and those the platform gives a route by what it is: 400 when it binds a value, 401
  when it requires a signed-in caller, 403 when it requires more, 413 and 415 when it takes a body, 429 when the limiter
  counts it, 503 unless it answers from the process alone; the answers in the order of their codes. The platform's own
  routes are typed: `/health` (`LivenessReport`), `/ready` (`ReadinessReport`, or its 503 problem), `/version`
  (`PlatformVersionInfo`).
- **A refused admin route is a line of the log** (`Platform.Shared.Security`, `PlatformAdminAuthorizationHandler`): a
  signed-in caller without the admin scope refused an admin route writes a Warning naming the route — who asked is the
  request's own enrichment; an anonymous caller writes nothing (its 401 names no refusal of an admin).
- **A check of the API document** (`Platform.Shared.Testing`, `ApiDocumentChecks`): `ProblemsOf(document)` names each
  operation with no success, each success that names no body (a 200 with nothing — 204 says there is none) or one of no
  named type, and each error answer that is not the platform's problem (a body with `errorCode` and `traceId`);
  `ReadAsync(client)` reads a started host's document. A service's test asserts `ShouldBeNone()` on it.
- **The identity provider's stand-in names when the account signed in** (`Platform.Shared.Testing`,
  `FakeIdentityServer`): its identity token carries `auth_time` — the authorization's moment unless a test chooses an
  earlier one (`SignedInAt`) — and it records the prompt of each authorization request (`AuthorizationPrompts`).

### Security

- **A client is counted by its network** (`Platform.Shared.Web`, `ClientNetworks`): the `/api` limit of an anonymous
  client counts an IPv6 address by its /64 — the prefix one home or device is given, inside which a client takes any
  address it likes, so counted by the full address it got a new budget at will — an IPv4 address by itself, and an IPv4
  address carried in IPv6 as the IPv4 one. `ClientNetworks.Of(address)` is the one key for any limit or lock a service
  keeps per client.
- **A service no longer sees the browser's cookies** (`Platform.Shared.Bff`, `TokenPropagationTransform`): a proxied
  request carried the browser's `Cookie` header — the session's secret among them — to the service behind, which knows
  the person by the token alone.

### Changed

- **An endpoint's answer is typed** (`Platform.Shared.Web`, `ResultExtensions.ToResponse`) — **breaking**: a success
  without a value is 204 (it was 200 with no body), one with a value 200 and the value, a failure the platform's problem
  as before; the answer's types are the endpoint's (`Results<NoContent, ProblemHttpResult>`,
  `Results<Ok<T>, ProblemHttpResult>`), so it declares the body of its success. `ToProblem`, which named a success a
  problem and hid its type, is gone.
- **A registry is read by page down to 100 000 rows** (`Platform.Shared.Validation`, `OffsetPageRules`): a page that
  reaches past `ListLimits.MaxOffsetRows` at its `pageSize` (`page × pageSize`) is a 400 under `page`,
  `Validation.PageTooDeep`, its params naming the limit (`maxRows`) — the database would walk the rows before it only to
  throw them away; what lies deeper is reached by a search, a filter or a sort. A page number past every integer reads
  the same.
- **A number travels as a number on every channel** (`Platform.Shared.Kernel`, `PlatformJson`) — **breaking**: HTTP read
  a number sent as a string (`"5"`) — ASP.NET's own default, which the policy did not override — while the bus and the
  cache refused one; such a body is now a 400 `Request.InvalidJson` under its field, and the API document types a number
  as a number (it said "integer or string", which a client's generated types took for both).
- **What a process shows a developer is its deployment's to say, not its environment's name** (`Platform.Shared.Web`) —
  **breaking**: `Diagnostics:ApiDocument` publishes the API document and the page that reads it (`MapPlatformOpenApi`,
  which replaces `UsePlatformSwagger`), `Diagnostics:StackTraces` puts an exception's stack into its error answer — both
  off without the key (they were on in Development, off elsewhere); the logs go to Seq when the configuration names the
  sink, whose address must then be an absolute http or https one in any environment (it was required in Production,
  whatever the configuration said); the environment file is read when it exists (it was required in Production — a
  deployment without its keys stops at the first one its settings' check misses). `UsePlatformTestHost` publishes the
  document, which a test reads.
- **A command's cache keys are flushed after its commit wherever there is a cache** (`Platform.Shared.Infrastructure`,
  `AddPlatformBehaviors`) — **breaking**: the step is always in the pipeline and flushes the collectors of the request's
  scope — the one a cache's registration adds, none without a cache; the flag `withCacheInvalidation` is gone, which
  turned the eviction off in silence where a service forgot it.
- **A scheduler names itself** (`Platform.Shared.Infrastructure`, `AddPlatformScheduler`): `Scheduler:Name` is required —
  a missing or blank one stops the start naming the key; it was `platform` by default, which would have made every
  service that forgot it one cluster on a shared database.

### Upgrade notes

- **An endpoint's answer:** `result.ToProblem(http)` is `result.ToResponse(http)`; a success without a value answers 204,
  not 200 — a test or a client that waited for 200 there waits for 204.
- **A route's own refusals in the API document:** a route declares the problems its domain may answer
  (`.ProducesProblem(StatusCodes.Status404NotFound)`); the platform adds the rest.
- **A number in a request:** a client that sent one in quotes sends it bare — a test that did so expects the 400.
- **The API document and the stacks by setting:** `app.UsePlatformSwagger()` is `app.MapPlatformOpenApi()`, called with
  no check of the environment around it; a deployment that publishes the document or shows the stacks says so —
  `Diagnostics:ApiDocument`, `Diagnostics:StackTraces` (a developer's stack: both `true`). The Seq sink and the
  environment file need nothing new: a deployment names the one and mounts the other as before.
- **The cache's eviction:** `AddPlatformBehaviors(withCacheInvalidation: true)` is `AddPlatformBehaviors()`.
- **A scheduler's name:** a service on the scheduler gives `Scheduler:Name` (the one its instances share).
- **A session names when it began:** `BffSession.SignedInAtUtc` is required — code that makes a session (a test seeding
  one) sets it.
- **Reading a session renews nothing:** a caller that relied on `ISessionStore.GetAsync` to keep a session alive calls
  `RenewAsync`.
- **An app's own requests:** an app marks what it asks by itself with `X-Background: 1`, or such requests keep its
  session alive as a person's do.

### Fixed

- **A BFF's API document says what its sign-in answers** (`Platform.Shared.Bff`): `/login`, `/signin-oidc`, `/logout`
  and `/signout-callback-oidc` are each a redirect (302) — the document said 200 of the first three and left the last out.
- **A query value shaped like the framework's message is no parameter's name** (`Platform.Shared.Web`): a value that
  could not be bound was named by its parameter read from the framework's message, and a value such as
  `a b" from "x` made that reading take a piece of the client's text for the name — in the answer's `errors` and in the
  log line. The name is now read inside the message's first quotes only.

## [1.33.1] - 2026-11-30

Two false alarms in the logs gone: the request log writes only the levels `Logging:LogLevel` lets through, and a
service starting on an empty database logs no failed command. A service takes the version as it is.

### Fixed

- **The request log obeys `Logging:LogLevel`** (`Platform.Shared.Web`): it wrote to Serilog past the logger factory
  whose filter that section is, so every line reached the sinks — in Production a probe that answers, at Debug, twice a
  minute per process; a level named for its category changed nothing. Its lines now pass only at a level the section
  lets through for `LoggingExtensions.RequestLogCategory` (`Serilog.AspNetCore.RequestLoggingMiddleware`), else for the
  default: at Information no probe that answers is written. The levels still come from that section alone.
- **An empty database logs no failed command** (`Platform.Shared.Infrastructure`, `MigrateWithAdvisoryLock`): Npgsql
  learns whether the migrations' history table exists by reading it and catches the missing table's error — after EF
  has logged the failed command as an Error, on every start against an empty database (every install until the data are
  live). The history table is made first now, as `Migrate` makes it itself; a table already there is left as it is.

## [1.33.0] - 2026-11-27

Access taken away ends at once: a backend-for-frontend ends every session of an account, its sign-out ends the identity
provider's sign-in too, and an expired token is refused within seconds. A process with no database consumes from the
bus, and every consumed message leaves a line. **Breaking** for a backend-for-frontend (its sessions' store and a new
setting); a service takes the version as it is.

### Added

- **An account's sessions end at once** (`Platform.Shared.Bff`): `BffAccountSessions.EndAllAsync(accountId)` deletes
  every session of an account — each is kept under its account too — and writes how many ended; the next request of any
  of them is a 401. A backend-for-frontend calls it when it learns from its events that the identity provider took the
  account's access away. Ending sessions already gone changes nothing.
- **Sign-out ends the identity provider's sign-in too** (`Platform.Shared.Bff`, OpenID Connect RP-Initiated Logout):
  `/logout` deletes the session, revokes its refresh token and sends the browser to the provider's end session
  endpoint, which sends it back to `/signout-callback-oidc` and on to the app. The provider's own sign-in outlived the
  session before: "sign in" after "sign out" in the same browser went through without the password. The new setting
  `Bff:PostLogoutRedirectUri` names the way back. With the provider out of reach the session ends all the same, and the
  browser goes to the app's root with `?signOutError=Bff.SignOutIncomplete`, a Warning written: the app tells the user
  the provider's sign-in is still open.
- **A process with no database consumes from the bus** (`Platform.Shared.Messaging`,
  `AddPlatformMassTransitConsumers(configuration, …)`): the platform's JSON policy, queue names, retries and trace, and
  no inbox — its consumers must give the same result however many times they run.
- **One line for every consumed message** (`Platform.Shared.Messaging`), as for every HTTP request: the message's type,
  its id and how long it took, under the trace of whatever published it, at Information — a Warning past
  `SlowRequests:Threshold`; category `Platform.Shared.Messaging.ConsumeLog`. A consumer that writes nothing of its own
  shows in a trace now.
- `FakeIdentityServer` (`Platform.Shared.Testing`): the end session endpoint (`EndSessionRequests`), an authorization
  answered with an error (`AuthorizationError`), a refresh held until a test lets it through (`RefreshGate`).

### Changed

- **An expired access token is refused after 30 seconds, not five minutes** (`Platform.Shared.Security`,
  `PlatformAuthOptions.ClockSkew`): the services took JwtBearer's default allowance for drifting clocks, which doubled
  the time a revoked access (a ban, a taken role) still got through.
- **A refused sign-in leads to the app, naming why** (`Platform.Shared.Bff`): `/signin-oidc` answers an error from the
  provider — an account the app refuses, say — with the app's root and `?signInError=Bff.SignInDenied` (or
  `Bff.SignInFailed`), and a Warning naming the provider's error; the browser was left on a bare error page.
- **A refresh never brings a session back** (`Platform.Shared.Bff`): its new tokens replace the session only while it
  exists, so one signed out or ended while the refresh ran stays ended.

### Upgrade notes

- **Breaking:** `ISessionStore` keeps the sessions under `{application}:sessions:` with an index per account; the old
  entries are not read, so everyone signs in again once. `DeleteAsync` takes the session; `ReplaceAsync` and
  `DeleteAccountSessionsAsync` are new.
- **Breaking:** a BFF needs `Bff:PostLogoutRedirectUri` — its public address with the path `/signout-callback-oidc`,
  registered at the identity provider as the client's post-logout address — and the provider's end session endpoint.
  `Bff:RedirectUri` must end with `/signin-oidc` (it always had to; a start now says so). `/logout` answers a redirect:
  the app signs out by a navigation (a form's POST), not a script's call.
- A service of the bus logs one line per consumed message at Information; a service that wants them quieter sets the
  level of `Platform.Shared.Messaging.ConsumeLog`.

## [1.32.0] - 2026-11-27

A test helper for an error answer; a service takes the version as it is.

### Added

- **An error answer is asserted whole** (`Platform.Shared.Testing`): `ShouldBeProblemAsync` passes when an answer has
  the status, the error code and a trace id, and gives its body for the checks of the rest (its `errors`, its
  `params`); `ShouldAllBeProblemsAsync` asserts a list of answers so and names each one that is not, by its request. A
  status alone passes where the request never reached the rule a test means — a route that does not exist answers 404
  too, with `General.NotFound`. The libraries' own tests of an error answer use it.

## [1.31.0] - 2026-11-27

A new package for a backend-for-frontend, and every package's description brought up to date; a service takes the
version as it is.

### Added

- **`Platform.Shared.Bff` — a backend-for-frontend's mechanics in one package** (`AddPlatformBff`, `UsePlatformBff`,
  `MapPlatformBffSignIn`, `MapPlatformBffProxy`): the sign-in by Authorization Code + PKCE with the refresh grant; a
  server-side session in Redis under the SHA-256 of a random secret the HttpOnly cookie carries; the access token
  refreshed in silence and attached to every proxied request — fetched as a step of the proxy pipeline, so a failure
  answers with the platform's problem body; the `X-CSRF` header on `/api`; sign-out with the refresh token revoked; the
  Data Protection key ring in Redis; a session required on every route, and the admin scope with it when the application
  says so; the release version a BFF reports (`Platform:Version`). An application gives its name, its session cookie's
  name and whether it requires an admin (`BffApplication`); its own routes and endpoints stay its own.
- **An access token's expiry is never guessed:** a token response without `expires_in` takes the access token's own
  `exp`; with neither, the sign-in or the refresh fails as the identity provider's fault (502
  `General.UpstreamFailure`), never a default lifetime assumed.
- **One refresh per session in flight:** the parallel requests of a page whose access token is due await the one refresh
  the first started (a task per session, removed when it ends, whatever the outcome; run in a scope of its own, so the
  first request ending ends it for no one). Each refresh mints a new refresh token: one at a time, the session keeps the
  only one a sign-out has to revoke.
- `FakeIdentityServer.OmitExpiresIn` (`Platform.Shared.Testing`): the token endpoint names no `expires_in`, as the
  protocol allows.

### Changed

- **Every package's description says what it gives now** — the text a package manager shows: those of Infrastructure,
  Messaging and Contracts named parts that are gone, and the others had fallen behind what they hold (Web's now names
  the OpenAPI document and an enum bound by its name).
- **The checks run on every push to `main`,** where the libraries' changes land: the build under the shared checks, the
  format gate and the tests. The pipeline ran on pull requests alone, which this repository does not take, so a change
  was first built and tested by its release. gitleaks reads the commits too: secrets and the platform's text rules,
  from their source here.

## [1.30.0] - 2026-11-26

A fix of the cache's read-through; a service takes the version as it is.

### Fixed

- **A read-through no longer puts back a value a write replaced while it read** (`Platform.Shared.Caching`): a reader
  that asked its source before a write committed cached the old value after the write's eviction — for the whole
  lifetime of the entry. Every write of a key (`SetAsync`, `RemoveAsync`) now moves the key's generation on, and
  `GetOrSetAsync` caches what its source answered only if the generation is still the one its miss noted (one script:
  nothing comes between the check and the write). The generation lives under the platform's own leading segment
  (`RedisPlatformCache.GenerationKey`, `platform:cache-generation:{key}`) for `GenerationLifetime` (one hour) after the
  last write; the scripts touch two keys, so the Redis is a single node. Nothing to change in a service.

### Changed

- **The packages are built with the one SDK `global.json` pins** (10.0.404), locally and in CI: the runner image also
  carries a newer SDK, which built 1.29.0 — its analyzers differ from the ones a developer runs.

## [1.29.0] - 2026-11-26

The first release from the repository recreated with its history free of any product: every package is published
anew. **Breaking** changes are marked below; what a service changes to take this version is under *Upgrade notes*.

### Added

- **`IUserContext.RequireUserId()`** — the one reading of the caller's account id: the token's subject as a `Guid`,
  or a refusal as unauthenticated (a `DomainException` of kind `Unauthorized`, a 401 `General.Unauthorized` with the
  platform's body) when the subject is missing, is no id or is the empty one. A route takes it instead of parsing
  `UserId` itself.
- **Test helpers a service's tests had copied** (`Platform.Shared.Testing`): `ShouldBeNone()` — a check that collects
  problems fails naming every one and how many (FluentAssertions' `BeEmpty` names only the first);
  `AddPlatformTestRemoteAddress` — the address a test host's every request comes from (an edge proxy's).
- **`RouteAccess`** (`Platform.Shared.Testing`): every route of a started test host, one per method, with the access
  it declares — whether it allows anonymous callers and the policies it names — so a service's test holds the routes
  anyone may call, and its admin routes' policy, to the lists it means.

### Security

- **Every route requires a signed-in caller unless it says otherwise:** `AddPlatformAuthorization` — and
  `AddPlatformSecurity`, which calls it — sets the fallback policy, so a route that declares no access of its own is
  closed instead of open to anyone (one forgotten `RequireAuthorization()` away). A route anyone may call declares
  `.AllowAnonymous()`, as the process's own `/health`, `/ready`, `/version` and the OpenAPI document do; a host with an
  authentication scheme of its own (a BFF's session) sets its own fallback after the call. **Breaking** for a route
  that was anonymous by omission.

### Changed

- **A cached entry carries the shape of its type** — the JSON names and types of what it holds, nested types, a
  collection's elements and an enum's members included, as a fingerprint read from the JSON policy's own contract:
  a reader of another shape (another version of the service on the same Redis while a deployment rolls, or an entry
  written before this version) takes it as a miss and goes to its source. A key no longer needs a version raised by
  hand when a cached type changes.
- **`GetOrSetAsync` never caches what its source did not find:** a `null` from the factory is returned and nothing is
  written (before, the null was written and read back as a miss), so the read-through a service wrote by hand around
  it is one call. `T` is a reference type, nullable where the source may find nothing — **breaking** for a value type.
- **The libraries build under their own shared checks:** every project of this repository — the packages and their
  tests — imports `Platform.Shared.Build` from its source (`Directory.Build.props` / `.targets` at the root), as a
  repository of the platform references the package: analyzers as errors, the banned APIs, the reference checks.
  What it found is fixed: unused `using` directives, a culture-dependent conversion and console sink, a logging
  argument computed when its level is off, the identity stand-in's authorization code taken from a random id (now
  random bytes — a code is a secret, not a key), broken `cref`s in tests.
- **The time comes from `TimeProvider`:** the audit and soft-delete stamps, an event's `OccurredAtUtc` and the
  outbox's age read the registered clock (`TimeProvider.System` unless a service or a test registers another before
  the platform's registrations), so a test can fix the time it checks. `Eventually` measures its wait with a monotonic
  stopwatch. **Breaking** for a code that constructs a platform interceptor itself: it passes the clock.
- **A service that only consumes gets the inbox, and no outbox to poll:** `AddPlatformMassTransitConsumers<TContext>`
  takes the service's database for the transactional inbox — a redelivered message is consumed once — and leaves the bus
  outbox out, with its delivery service and readiness check. Before, it took no database, so a redelivered message was
  consumed twice, and a consumer-only service with a database had to take `AddPlatformMassTransit`, whose bus outbox
  polled an outbox nothing wrote to. **Breaking**: the entry takes the database's context.
- **Every aggregate's optimistic concurrency is the platform's mapping:** `UsePlatformNpgsql` brings an EF Core
  convention (`PlatformMapping`) that gives each aggregate root PostgreSQL's `xmin` as its concurrency token and bounds
  an auditable entity's `CreatedBy` / `UpdatedBy` — an aggregate whose configuration forgot `xmin` lost the second of
  two concurrent changes without a word. A configuration that maps the same keeps it; it is no longer needed.
- **A command's save looks for its changes once:** `SaveChangesBehavior` runs EF's change detection one time and
  saves with it off — every read of the change tracker (its own and each interceptor's) and the save had compared every
  tracked entity with its snapshot again, seven times a command. The audit and soft-delete interceptors set what they
  stamp through the entity's entry, which the save writes without looking.
- **A deployment's own limit on a request's body stands:** Kestrel's own key, `Kestrel:Limits:MaxRequestBodySize`,
  sets the limit of every route, and the platform's 64 KB is its default — before, `AddPlatformWeb` overwrote the key.
  A route that declares its own limit keeps it either way.
- **Every outcome is written once, at its level:** a request refused through the `Result` it returns is a Warning
  naming its error codes (before, it read as handled); a request that throws ends in `LoggingBehavior` with a Debug line
  only, as what hosts it writes the failure — the HTTP error handler a rejection as one Warning and a fault as one Error
  with its stack (before, a fault's stack came twice, a rejection two Warnings, and a lost `xmin` update or a unique
  race was an Error with a stack), the bus and the scheduler theirs.
- **A rejected binding names the parameter, not the value the client sent:** the framework's message quotes the value,
  so the error handler's line names the fields instead.
- **A probe that answers is written at Debug:** `/health` and `/ready` carry the platform's mark, and the request log
  writes them below Information — a container's health check asks twice a minute; a failed one is an Error as before.
- Every explicit line of the libraries is a `[LoggerMessage]` method (the cache, the cache's eviction, the save of a
  command, the error handler).

### Fixed

- **A cached entry that cannot be read is a miss,** logged as a Warning: before, the read threw and failed its caller,
  whom the cache never may fail.

### Removed

- `PlatformConsumerDefinition` (obsolete since 1.11.0: every endpoint gets the retry policy from the entry point) and
  `MessageHeaders` (constants of headers nothing sets or reads). **Breaking** for a code that still named them.
- `BaseEntityTypeConfiguration`: no service used it, and it named the columns by hand over the snake_case convention;
  what it mapped (`xmin`) the platform's convention maps. **Breaking** for a configuration that derived from it.
- `StorageBuckets` and `StorageFolders`: a service names its own buckets and folders, which it passes to
  `AddPlatformObjectStorage`. **Breaking** for a service that used their constants.

### Upgrade notes

What a service changes when it moves to this version — the first two its build demands, the rest it does not:

- A service that took `StorageBuckets` or `StorageFolders` declares its own bucket and folder constants.
- A test double of `IPlatformCache` takes the new `GetOrSetAsync` signature (`T : class?`); a cache-policy test runs
  better on the test run's Redis than on a double.
- A service that only consumes and registered its bus with `AddPlatformMassTransit<TContext>` takes
  `AddPlatformMassTransitConsumers<TContext>`: the same inbox, no bus outbox polling its database; it drops
  `Messaging:Outbox` from its settings, if it had it.
- A route reads its caller's id with `IUserContext.RequireUserId()` instead of parsing `UserId` and answering
  `Results.Unauthorized()` itself.
- A route anyone may call declares `.AllowAnonymous()`; one that declares nothing is now closed. A service's test holds
  its open routes, and its admin routes' policy, to their lists with `RouteAccess.Of`.
- A read-through written by hand around `GetAsync` and `SetAsync` becomes `GetOrSetAsync`, nullable where the source
  may find nothing; a cache key drops the version segment raised by hand — an entry carries its type's shape.
- A configuration drops what the platform now maps: an aggregate root's `builder.Property<uint>("xmin").IsRowVersion()`
  and the `HasMaxLength(100)` of `CreatedBy` / `UpdatedBy` (the migration's model stays the same: EF reports no
  pending change).
- A test that constructs a platform interceptor (`AuditableInterceptor`, `SoftDeleteInterceptor`,
  `DomainEventDispatcherInterceptor`) passes a `TimeProvider`; a service's own code that takes the current time takes
  the registered `TimeProvider` too.
- A test asserting a list of problems with `BeEmpty` uses `ShouldBeNone()`; a test host's requests from an edge proxy's
  address come from `AddPlatformTestRemoteAddress`.

## [1.28.0] - 2026-11-25

### Added

- **`Platform.Shared.Build` — the platform's shared checks**, one build package a repository references once for every
  project (a `GlobalPackageReference` in its `Directory.Packages.props`); nothing of it reaches a running service. The
  .NET analyzers at their recommended set with code style in the build, every warning an error; raised: a
  `CancellationToken` passed on, dead code, a namespace that follows the folders, a log line as a `[LoggerMessage]`
  method; turned off with the reason: what decides nothing at the platform's scale. Banned in code, not in tests: a
  random key (`Guid.NewGuid`), the clock read directly (`DateTime.UtcNow` and its kin), a setting read by its key
  (`GetValue`), a controller, a MediatR notification, the EF mapping attributes; in a domain and an application layer, a
  query's operators. The references of a project: no package the platform does not use (a convention mapper, an
  in-memory database, a vendor's telemetry or storage SDK), the S3 SDK only in the storage library, a service's layers
  by the dependency rule, the license-pinned packages at their versions, no version override. NuGet's audit of
  vulnerable packages, transitive ones included, fails the restore. And the secret scanner's text rules for a pipeline
  step (`gitleaks/platform.toml`, extending a repository's own configuration): a design document's section, number or
  name, Russian text, a local absolute path, a bot's token. Proven on small projects that each break one rule
  (`GateTests`). The libraries take it themselves once their code keeps it.
- **A request's body is at most 64 KB by default** (`RequestLimits.DefaultBodyBytes`; `AddPlatformWeb` sets Kestrel's
  limit, which was about 28.6 MB): a larger body is refused with 413 `General.PayloadTooLarge` as it is read, before it
  is buffered or bound. A route that takes more declares it — ASP.NET Core's `RequestSizeLimitAttribute` as the
  endpoint's metadata, a proxied route its `MaxRequestBodySize`. **Breaking** for a route that accepted more without
  declaring it.
- **Every package carries the libraries' icon** (`src/Directory.Build.props`): an IDE's package manager shows it beside
  the package's name.
- **A release page on GitHub for every version:** the tag's pipeline publishes it after the packages — the version's section of this changelog, where the packages are and the changes since the version before. A tag without a section here publishes nothing.

## [1.27.0] - 2026-11-21

### Added

- **A service probes its own readiness for a container's health check** (`ReadinessProbe`): a chiseled image has no
  shell and no HTTP tool, so its `HEALTHCHECK` runs the service itself with `--healthcheck`; the service's first
  statement (`if (await ReadinessProbe.RunIfAskedAsync(args) is { } exitCode) return exitCode;`) then asks the running
  process's `/ready` on the loopback — at the port Kestrel listens on — and exits 0 while it serves (ready or degraded)
  or 1 when it is unready, unreachable or slower than 4 seconds, without building a host. Docker learns that a process
  is ready, not only that it started: `docker compose up --wait` and `depends_on: service_healthy` wait for it.

### Security

- **The libraries restore from nuget.org alone** (`nuget.config` clears every other source): their dependencies are
  all public, and the machine's own configuration added a private feed to every local restore, which CI never had.
  Nothing in the packages changes.

### Dependencies

- `Platform.Shared.Infrastructure` no longer references `Microsoft.Extensions.Logging.Abstractions` itself: the ASP.NET
  Core shared framework it references carries it (NU1510). Its package loses that dependency from the next version on;
  a service gets the same assembly from the framework.

## [1.26.0] - 2026-11-19

### Added

- **A service's buckets are created at start** (`AddPlatformObjectStorage(configuration, buckets)`): before the service
  takes requests, each bucket it names is created unless it exists — a service owns its buckets as it owns its schema,
  and a storage that cannot be reached stops the start. Nothing created them: a bucket was assumed to exist.
- **An object is read with its type and ETag** (`IObjectStorageClient.GetObjectAsync` returns a `StoredObject`, or null
  when there is none), and **removed by prefix** (`DeletePrefixAsync`).
- **The tests' object storage** (`TestObjectStorage`, `Platform.Shared.Testing`): Garage (`TestImages.Garage`), one node
  set up at start with one key, and the `ObjectStorage` settings of a test host pointed at it.

### Changed

- **`ObjectStorage:Region` is required** — **breaking**: requests are signed for the region the storage is configured
  with. A missing one stops the start, naming the key.
- **`GetObjectAsync` returns a `StoredObject`** (content, type, ETag, length; disposing it closes the connection) or null
  for a missing object — **breaking** for a caller of the stream it returned.
- **The S3 client sends a checksum only where an operation requires one**
  (`RequestChecksumCalculation`, `ResponseChecksumValidation` = `WHEN_REQUIRED`): the SDK's default puts one in a trailer
  of a chunked body on every request, which S3-compatible storages need not understand — Garage refuses the write.

## [1.25.0] - 2026-11-18

### Changed

- **In Production the logs go to Seq** (`UsePlatformSerilog`) — **breaking** for a service in Production without it: the address of the Seq sink, `Serilog:WriteTo:Seq:Args:serverUrl` (`LoggingExtensions.SeqServerUrlKey`), is required, an absolute http or https address, and without it the service does not start, naming the key. Without the sink such a service wrote only to its container's console, and the loss showed only when the logs were needed. Elsewhere the sink is written only when the configuration names it.

### Upgrade notes

- A service's `appsettings.json` names only the console sink, in the named form (`"WriteTo": { "Console": { "Name": "Console" } }`); the Seq sink — its name and address — comes from the deployment's environment (`"WriteTo": { "Seq": { "Name": "Seq", "Args": { "serverUrl": "…" } } }`), so the two sit side by side.

## [1.24.0] - 2026-11-18

### Added

- **The environment file** (`UsePlatformEnvironmentFile`, `Platform.Shared.Web`): a deployment's addresses, connection strings, secrets and keys in one JSON file, shaped like `appsettings.json`, which the deployment mounts into the container (`/run/secrets/environment.json` by default) and the service reads as its last configuration layer — over `appsettings.json`, which keeps only the product's behaviour, and over environment variables. In Production the file is required: without it the service does not start, and the error names its path; elsewhere it is read when it exists. It is read once, and a file that is not JSON stops the start.
- **`PublicAddress`** (`Platform.Shared.Kernel.Hosting`): the rule for a service's public address — https, or plain http only when it is local — for the services and the BFFs to check their own addresses with (`IsAllowed`, `IsLocal`, `Requirement` for the message).
- **The environment keys of a settings file** (`SettingsChecks.EnvironmentKeysIn`, `Platform.Shared.Testing`): a service's test lists the keys of its product's behaviour, and every other key its `appsettings.json` holds — an address, a connection string, a secret, an empty default too — is reported.
- **The test host names an identity provider** (`UsePlatformTestHost`): `Auth:Authority` is `http://identity.localhost` (`TestHostExtensions.IdentityProviderAddress`), a local address nothing calls — a test signs in by request header — so a service whose `appsettings.json` no longer holds the address still starts under test.

### Changed

- **The registrations read the service's connection string themselves** — **breaking**: `AddPlatformDbContext<TContext>(configuration)` and `AddPlatformScheduler(configuration)` take the database from `ConnectionStrings:Default` (they took the connection string). A missing or empty one stops the start with an error naming the key; an empty committed default (`"Default": ""`) used to pass the service's own check and fail in the driver at the first migration, naming nothing.
- **Redis is read from one key** — **breaking**: `AddPlatformRedis` and `AddPlatformRedisCache` take the connection string from `ConnectionStrings:redis` only (the name the local orchestration gives it too); the fallback `Redis:ConnectionString` is gone. A missing or empty one stops the start, naming the key.
- **The identity provider's address decides whether its metadata needs https** — **breaking**: `Auth:RequireHttpsMetadata` is gone. An `Auth:Authority` on https is reached over https only; one on plain http is accepted only when it is local — `localhost`, a name under `.localhost`, a loopback address — and anything else stops the start, naming the key. One setting says it once: a separate flag could contradict the address.

### Upgrade notes

- A service calls `builder.UsePlatformEnvironmentFile()` first, right after the builder is created; its deployment mounts the environment file at `/run/secrets/environment.json` (required in Production).
- A service registers its database with `AddPlatformDbContext<TContext>(configuration)` and its scheduler with `AddPlatformScheduler(configuration)`, drops its own reading of `ConnectionStrings:Default`, and drops the empty `ConnectionStrings:Default` from its `appsettings.json`.
- A service drops `Redis:ConnectionString` from its settings: Redis is `ConnectionStrings:redis` only.
- A service drops `Auth:RequireHttpsMetadata` from its settings: a local `Auth:Authority` on http is still accepted, any other must be https.
- A service's test checks its `appsettings.json` with `SettingsChecks.EnvironmentKeysIn`; a test host started by `UsePlatformTestHost` has an `Auth:Authority` of its own.

## [1.23.1] - 2026-11-12

### Changed

- Bumped the .NET packages to the security servicing release **10.0.15** (from 10.0.13). Nothing changes for a caller.

## [1.23.0] - 2026-11-09

### Added

- **What a service's integration tests start from** (`Platform.Shared.Testing`): `ServiceTestContainers.StartAsync(database, withRedis)` (the run's PostgreSQL, created as the platform's, and a Redis), `UsePlatformTestHost(connectionString, redisConnectionString)` (the Testing environment, the run's stores, no broker, quiet logs; a fixture's own settings go after it), `AddPlatformTestAuthentication` with `HttpClient.SignedInAs` (sign-in by request header: the real authorization, no identity provider) and `SchemaChecks.ShadowProperties` (a column no code sets). The package references `Testcontainers.Redis`.

## [1.22.0] - 2026-11-09

### Added

- **A test chooses the access tokens `FakeIdentityServer` issues** (`AccessTokenAtSignIn`, `AccessTokenAtRefresh`; `Platform.Shared.Testing`): a client that reads a token's claims, a BFF deciding by its scopes, is given a JWT. By default they stay the opaque constants.

## [1.21.0] - 2026-11-09

### Added

- **`FakeIdentityServer` signs in** (`Platform.Shared.Testing`): the authorization endpoint hands back a code at once, and the token endpoint exchanges it for tokens and an identity token signed by the published key set, for the account in `Subject`; `AccessTokenLifetime` sets `expires_in`. A BFF's test can now go through the whole sign-in flow against its real OpenIddict client.
- **`ClaimsPrincipal.HasScope`** (`Platform.Shared.Security`): the one reading of a token's scopes, whether it carries them as one space-delimited claim or one claim per scope, by a scope's whole name. `IUserContext.HasScope` and the admin requirement go through it, and code holding only a principal (a SignalR hub) no longer parses the claims itself.

### Changed

- **A rejection (4xx) is logged without a stack** (`GlobalExceptionHandler`): one Warning with the error code and the reason. A stack belongs to a failure of ours, so a 5xx keeps it; a request refused by design no longer writes one.

## [1.20.0] - 2026-11-08

### Added

- **`EnumName<T>`** (`Platform.Shared.Web`) — an enum in a query, read exactly as the responses spell it. An endpoint declares its parameter with it (`[FromQuery] EnumName<Status>? status`, the value in `status?.Value`): the framework binds it through its `TryParse`, in the endpoint, and anything but a member's exact name is the 400 every wrong query value gets (`Request.InvalidValue` under the parameter). The OpenAPI document describes it as a string of the members' names.

### Fixed

- **A wrong enum in a query was refused before authentication** (1.19.0, `UsePlatformWeb`): an anonymous caller got a 400 naming a parameter of a route it may not use instead of a 401, and each such request threw and wrote a Warning, ahead of the rate limiter. That check is gone: an enum is read at binding, in the endpoint (`EnumName<T>`), so a caller without access gets its 401 or 403 first. A wrong value is now `Request.InvalidValue` under the parameter, as for any other type — **breaking** for a client that read the `Validation.Enum` of 1.19.0.

### Upgrade notes

- An enum parameter of a query is declared `EnumName<T>`; a plain enum goes back to the framework's binding, which also takes a number. A test that sends a wrong enum in a query expects `Request.InvalidValue`.

## [1.19.0] - 2026-11-08

### Changed

- **An enum in JSON is read by its name only** (`PlatformJson`, so on every channel: HTTP, the bus, SignalR, the cache): `"kind": 1` read as that member, and a number naming no member as a value of none, left to fail later or never. In a request body it is now a 400 `Request.InvalidJson` under the field — **breaking** for a client that sent a number. The responses do not change: enums were always written by name; a value of no member, which only a bug can produce, now fails instead of going out as a number.

### Fixed

- **A query or route value of the wrong type named no field** (`limit=abc`): the 400 carried only `General.BadRequest`. It now lists `{ field: "limit", code: "Request.InvalidValue" }`, the parameter by name and never the value sent.
- **An enum in a query was read three ways:** another spelling was a 400 naming no field, a number that names a member passed as that member, a number that names none failed later. Any value not spelled exactly as the responses spell it is now a 400 `Validation.Enum` under the parameter, on every endpoint, from the endpoint's own signature (`UsePlatformWeb`). The check runs before authentication, like the routing, so such a request gets its 400 before a 401. **Breaking** for a client that sent a number.

### Upgrade notes

- A service drops `IsInEnum` from a validator of an enum that arrives by HTTP: an undefined value no longer gets that far, in a query or in a body. A test that sends a misspelled enum in a query expects `Validation.Enum` under the parameter, one that sends a number in a body `Request.InvalidJson` under the field.

## [1.18.1] - 2026-11-08

### Fixed

- **The migration lock could stay held, and every later start wait for it** (`MigrateWithAdvisoryLock`, `Platform.Shared.Infrastructure`): the session-level advisory lock was taken and released by separate commands, each on whichever pooled connection came first. With anything else in the process using the pool meanwhile — a host's background services start while its startup code still runs — the release went to another connection, the lock stayed with the first one, idle in the pool, and the next start (another instance, a restart) waited for it until its command timed out. The lock, the migrations and the release now run on one connection, held open throughout.

## [1.18.0] - 2026-11-06

### Added

- **The platform's database, checked at start** (`PlatformDatabase`, `Platform.Shared.Infrastructure`): UTF-8, collated by PostgreSQL's built-in provider (`C.UTF-8`, PostgreSQL 17 and later) — strings ordered by code point, the same on every server and after every OS upgrade (a libc collation changes with the C library, and the indexes built on it silently go wrong), with Unicode upper and lower case. `MigrateWithAdvisoryLock` checks it before the migrations, and on another database the service does not start: the error names what differs and how to create the database. A column that needs a language's order says so in its own migration, with an ICU collation.
- **The test infrastructure is the platform's** (`Platform.Shared.Testing`): `TestImages` pins the images every test runs on to the versions the local stack runs — PostgreSQL 18.3 (on Debian, as the stack's), Redis 8.6, RabbitMQ 4.3 (the tests ran on PostgreSQL 16 on Alpine, Redis 7 and RabbitMQ 3) — and `TestPostgres.Builder()` creates the test cluster as the platform's database. `Platform.Shared.Testing` references `Testcontainers.PostgreSql`.

### Upgrade notes

- **Breaking for a database created otherwise:** an image's default cluster is collated by libc, and a service on it no longer starts. Recreate the database with `initdb --encoding=UTF8 --locale-provider=builtin --builtin-locale=C.UTF-8` (an image: `POSTGRES_INITDB_ARGS`) — locally, reset its volume; a pre-release schema loses nothing.
- A service's tests build their containers with `TestPostgres.Builder()` and `TestImages.Redis` / `TestImages.RabbitMq` instead of image names of their own.

## [1.17.1] - 2026-11-06

### Fixed

- **A list test did not recognize a backward index scan** (`ListChecks.AssertIndexedAsync` with an index, `ListChecks.PlanUsesIndex`): a descending order reads an ascending index backward, and the plan says `Index Scan Backward using …`, which the check did not count — so a descending list served by the named index failed its test.

### Upgrade notes

- A test that names the index serving a query gives the table a realistic volume and vacuums and analyzes it first: on a table of a few rows the planner finds any index cheapest, and a new GIN index's pending list makes it look costly until a vacuum — the named index is then the planner's choice only on statistics like a live table's.

## [1.17.0] - 2026-11-06

### Changed

- **Every settings section the libraries read is checked when the service starts.** A missing or invalid value stops the start with an error naming its key, instead of a silent fallback or a failure at the first request. Each section has a settings class: `RateLimiting` (`RateLimitingOptions` — every limit and window positive; the defaults stay 30 writes and 300 reads a minute), `ForwardedHeaders` (`TrustedProxiesOptions` — every proxy an IP address, every network in CIDR form), `ObjectStorage` (`ObjectStorageOptions` — an absolute http(s) address and both keys), `Auth` (`PlatformAuthOptions` — an absolute http(s) authority, https while `RequireHttpsMetadata` is true, an audience) and `RabbitMQ` (`BrokerOptions` — a host).
- **The token validation and the bus read their own settings** — **breaking**: `AddPlatformSecurity(configuration)` takes the `Auth` section (it took the authority, the audience and the HTTPS flag), and `AddPlatformMassTransit<TContext>(configuration, …)` / `AddPlatformMassTransitConsumers(configuration, …)` take the broker from `RabbitMQ:Host` (they took the host). A service no longer passes these values in — nor falls back to `localhost` when they are missing.

### Upgrade notes

- A service calls `AddPlatformSecurity(builder.Configuration)` and `AddPlatformMassTransit<TContext>(configuration, …)` / `AddPlatformMassTransitConsumers(configuration, …)`, and drops its own reading of `Auth:*` and `RabbitMQ:Host` with its `localhost` fallbacks; its `Auth` section names `Authority`, `Audience` and — for a local identity provider over http — `RequireHttpsMetadata: false`. A test host sets `RabbitMQ:Host` (`TestBroker.UnreachableHost`) in its configuration.
- `Platform.Shared.Storage` references `Microsoft.Extensions.Options.ConfigurationExtensions`.

## [1.16.0] - 2026-11-06

### Changed

- **Serilog is the provider of the logger factory, no longer the factory itself** (`UsePlatformSerilog`): only the Microsoft.Extensions.Logging factory redacts, and with Serilog as the factory the redacting one handed Serilog nothing. The framework's default providers are still not used.
- **The levels are the standard `Logging:LogLevel` section's, and only its**: Serilog now passes every level it is handed and decides only where and how lines go (sinks, template, enrichers); `Serilog:MinimumLevel` no longer filters anything. Unless the section names them, `Microsoft.AspNetCore` and `Microsoft.EntityFrameworkCore` start at Warning.
- **Fewer, more telling request lines.** `LoggingBehavior` writes the entry of a request at Debug, the end of a command at Information and the end of a query at Debug (the request log already has a line for it under the same trace id); a request slower than `SlowRequests:Threshold` (default 500 ms) is a Warning naming its handler — a consumer's too. The request log (`UsePlatformRequestLogging`) writes a request as Information, a slow one as a Warning and a 5xx as an Error, and writes through the application's logger rather than the static one.
- **A text search needs at least three characters** (`ListLimits.MinSearchLength` 2 → 3, `ValidSearch()`): a "contains" search runs on a trigram index, and a pattern of one or two characters gives it no trigram to look up, so the whole index was read. A shorter `q` is a 400 under `q` — **breaking** for a client that sent two characters.

### Added

- **A list test names the index that must serve a query** (`Platform.Shared.Testing`): `ListChecks.AssertIndexedAsync(db, query, table, index)` also requires the plan to read that index, and `ListChecks.PlanUsesIndex(plan, index)` tells it. "No `Seq Scan`" alone passes another index than the one meant — the full one where a partial index should serve.

- **Scheduled jobs on Quartz.NET** (`Platform.Shared.Infrastructure`): `AddPlatformScheduler(configuration, connectionString).AddJob<TJob>(name)` runs a service's jobs on the schedules its `Scheduler:Jobs:{name}:Cron` names (a Quartz cron, seconds first, read in UTC; a missing or invalid one stops the start). The schedules, the jobs' state and their run history live in the service's database, in Quartz's own `qrtz_` tables, which Quartz creates when they are missing — so a restart loses nothing and runs nothing at start. The instances of a service are one cluster: a run is taken by one of them; a job never runs twice at once, while different jobs run in parallel; a run missed while the service was down runs once when it is back. A job runs in a scope of its own. A failing run is logged at Error with its exception, and the next one stays scheduled; the start and the end of a run are logged at Debug — what a run did is the job's own line.

- **A lock by key for the current transaction** (`Platform.Shared.Infrastructure`): `Database.LockForTransactionAsync(key)` takes PostgreSQL's transaction-level advisory lock, so of two requests that "find or create" the same thing at once the second waits for the first to commit and finds what it created instead of inserting a duplicate (a unique index stays the guarantee). Another key never waits; a command holds the lock until it commits; outside a transaction the call is refused.

- **Personal data is masked in the logs** (`UsePlatformSerilog`; `[PersonalData]` in `Platform.Shared.Infrastructure`): a `[LoggerMessage]` parameter marked `[PersonalData]` — an e-mail address — reaches Serilog as `*****`, in the message and in the property alike, through the .NET redaction (`Microsoft.Extensions.Compliance.Redaction`). Only marked parameters of source-generated log methods are masked; content (a message's text, a password, a token) is not logged at all. The generator that keeps such a parameter apart comes with `Platform.Shared.Infrastructure` (`Microsoft.Extensions.Telemetry.Abstractions`).

- **Reads have a rate limit of their own** (`AddPlatformRateLimiting`): GET and HEAD under `/api` are limited per user (the client address when anonymous) by `RateLimiting:ReadPermitLimit` (default 300) per `RateLimiting:ReadWindowSeconds` (default 60), counted apart from writes — a script could otherwise hammer a search without end, and a burst of reads never eats the writes' budget. A rejection is the same 429 with `Retry-After`.

### Fixed

- **PATCH was not rate-limited:** only POST, PUT and DELETE counted as writes. PATCH does now.
- **A write refused by a unique index answered 500.** Two requests racing for one key (a double submit, two users at once) ended as `500 General.Internal`. A unique violation (PostgreSQL `23505`, found down the exception chain — EF Core wraps it) is now `409 General.Conflict`, logged as a Warning.

### Upgrade notes

- A service with scheduled jobs calls `AddPlatformScheduler` with its own connection string and names each job's cron under `Scheduler:Jobs`. Its database account needs to create tables the first time (Quartz creates its `qrtz_` tables); a later Quartz version that changes them comes with its migration scripts. `Platform.Shared.Infrastructure` references `Quartz` 4.
- A service sets its levels in `Logging:LogLevel` and drops `Serilog:MinimumLevel` (it filters nothing now); a slow-request threshold other than 500 ms goes under `SlowRequests:Threshold`.
- A service marks the personal data of its log methods with `[PersonalData]` — on `[LoggerMessage]` methods only; a plain `LogInformation(…)` call writes its values as they are.
- A test host that replaces the logging providers (`AddPlatformTestLogging`) now replaces Serilog with them: the platform logging writes through the providers.

## [1.15.0] - 2026-10-30

### Added

- **`Platform.Shared.Validation`** — a new package for the shared FluentValidation rules of a service's application layer, with no ASP.NET dependency (only the Kernel and FluentValidation): a query's validator in the application layer can use them without pulling the web stack into that layer.
- **Reading a registry by offset** (`Platform.Shared.Infrastructure`): `ToOffsetPageAsync(spec, request)` reads page `page` of `pageSize` rows in the order the request names — only the fields the `ListSpec` declares (a registry may sort by several), the id last, so the order is total and the pages never overlap — with the total of the filtered rows, as an `OffsetPage<T>` (Kernel; `items`, `totalItems`). `ToOffsetQuery` is the same query unexecuted, for a service's index check. A service no longer orders a registry by hand.

### Fixed

- `Entity<TId>`'s constructor for EF Core left `Id` unset as far as the compiler could see (warning `CS8618`).

### Changed

- **The rules of a list request moved to `Platform.Shared.Validation`** (namespace `Platform.Shared.Validation`): `CursorPageRules<T>`, `OffsetPageRules<T>`, `ListSearchRules.ValidSearch()`. 1.14.0 put them in `Platform.Shared.Web`, so a validator next to its query would have made the application layer depend on ASP.NET. The error codes are `ListErrorCodes` (Kernel); the `ListValidationCodes` alias is gone. **Breaking** for a caller of the 1.14.0 location (no service used it yet).

## [1.14.0] - 2026-10-30

### Added

- **`PlatformPolicies.Admin`** — the name of the admin authorization policy, for `RequireAuthorization(PlatformPolicies.Admin)` instead of a string literal at every call site (it equals the old literal `"platform.admin"`, so existing call sites keep working).

- **The client's address behind the edge proxy.** `UsePlatformWeb` applies `X-Forwarded-For` / `X-Forwarded-Proto` first, so the limits per address, the logs and the URLs a service builds see the client — but only from the proxies the configuration trusts: `ForwardedHeaders:KnownProxies` (addresses) and `ForwardedHeaders:KnownNetworks` (CIDR). With none configured the headers are switched off (the framework would otherwise take them from any caller once its loopback default is cleared), so a client cannot claim another address or scheme.

- **The outbox in readiness.** A publisher (`AddPlatformMassTransit`) gets an `outbox` check: once the oldest undelivered event has waited longer than `Messaging:Outbox:MaxAge` (default one minute) it is reported `Degraded` — the service stays ready, the events wait. The bus check alone did not see a broker outage in a service that only publishes.
- **`AddPlatformRedisCache`** — the Redis registration for a process that uses Redis only through `IPlatformCache`: a failing Redis is reported `Degraded` and the process stays ready. `AddPlatformRedis` keeps Redis required (a BFF's sessions).
- `ITransientFailureClassifier` (Kernel) — a client's registration declares which of its failures mean "temporarily unavailable"; `AddPlatformRedis` declares a lost Redis connection.
- **A process's own readiness and version, the way its endpoints state them** — for a process that reports itself elsewhere too (an operations overview): `HealthReport.ToReadinessReport()` (the `/ready` statuses `ReadinessReport.Ready` / `Degraded` / `Unready`, every check by name) and `PlatformVersionInfo.FromAssembly(assembly, name, environment)` (the `/version` metadata of a named build, build time included).
- **The list contract** (`Platform.Shared.Kernel.Paging`, rules in `Platform.Shared.Web`). Feeds — lists that change while read — page by cursor: `CursorPageRequest` (`limit`, `before` / `after`, `sort`) → `CursorPage<T>` (`items`, `nextCursor`, `hasMore`); registries page by offset: `OffsetPageRequest` (`page`, `pageSize`, `sort`) with the existing `PageResult<T>`. A sort is JSON:API style (`-sentAt`), read only from the fields the resource declares (`ListSortSpec`) and always closed by `id`. The cursor (`PageCursor`) is opaque base64url of the boundary item's sort key and id, bound to its sort — a cursor of another sort is refused. `CursorPageRules<T>` / `OffsetPageRules<T>` and `ValidSearch()` turn a bad request into a 400 under the field the client sent (`limit` 1..100, `page` ≥ 1, `pageSize` 1..100, `q` 2..100 characters; `Validation.SortNotAllowed`, `Validation.InvalidCursor`) — `page=0` used to reach the database as a negative offset and answer 500.
- **Reading a feed by keyset** (`Platform.Shared.Infrastructure`): a `ListSpec<TEntity>` maps a resource's declared sort fields to entity members; `ToCursorPageAsync(spec, request)` reads one page with PostgreSQL's row-value comparison `(key, id) < (@key, @id)` (served by the composite index) — `before` a cursor are the smaller keys, `after` the greater, read toward the cursor and returned in the list's order, one row more than the limit telling whether there is more. New rows never shift a page. A page also carries `previousCursor` (its first item), so a client reads `after` it for what arrived meanwhile. A cursor whose key is not the field's type is a 400 under its parameter.
- **List checks for the services' tests** (`Platform.Shared.Testing.ListChecks`): `AssertIndexedAsync` — `EXPLAIN` of a list's query with sequential scans off names no `Seq Scan` on its table (an index can serve it); `WalkAsync` — walks a feed page by page, writing between pages, and fails on a row read twice.
- **snake_case names in the database.** `AddPlatformDbContext` names every table, column, key and index in snake_case (`EFCore.NamingConventions`) — the PostgreSQL convention — the MassTransit inbox and outbox tables included (they run unchanged on them). A name set explicitly keeps it: ASP.NET Identity and OpenIddict name their tables (and Identity a few indexes) explicitly, so their columns and keys follow the convention while their table names stay as the framework sets them until the service renames them. The configuration is one public method, `UsePlatformNpgsql(connectionString)`, which a service's design-time factory calls too, so its migrations describe the schema it really uses.
- **Test stand-ins in `Platform.Shared.Testing`:** `FakeIdentityServer` — the OpenID Connect authority of a BFF on a real port (discovery, key set, refresh grant or `invalid_grant`, revocation, with what reached it recorded); `TestBroker.UnreachableHost` — a broker address that never resolves, so a service's test host starts and serves without publishing into a developer's local broker.

### Fixed

- **A temporarily unavailable dependency answered 500.** A request that failed because the database or Redis was unreachable (or anything timed out) got `500 General.Internal`. It now gets `503 General.ServiceUnavailable` with `Retry-After` — found down the whole exception chain, as EF Core and the providers wrap the original failure.
- **The cache failed with Redis.** `IPlatformCache` threw when Redis was down, so every cached read failed although the database could answer. The cache is now best effort: a read is a miss, a write or removal is skipped (logged); each Redis call is bounded by a one-second timeout, and after repeated failures Redis is bypassed for ten seconds instead of every request waiting for it.
- **A request the client aborted was logged as an error** and answered with a 500 body nobody read. It now ends as 499 without a body and logs nothing above Debug.
- **A command was not one transaction.** `SaveChangesBehavior` saved once at the end, but a store that saves on its own inside a handler (ASP.NET Identity's `UserManager`) committed earlier and stayed committed when the command failed afterwards — e.g. an account without its profile. A command now runs in one database transaction; inside a transaction someone else opened (a consumer in the transactional outbox) it joins that one and leaves the commit to its owner.
- **An event raised without a state change was dropped.** The behavior skipped `SaveChangesAsync` when no entity had changed, so the outbox never saw a domain event an aggregate raised without changing a field. Such an aggregate now counts as a change.

### Upgrade notes

- A service that uses Redis only as a cache switches `AddPlatformRedis` to `AddPlatformRedisCache`.
- A test that expected 500 for an unreachable database or Redis now gets 503.
- `Platform.Shared.Caching` references `Polly.Core`.
- **The schema changes names.** A service regenerates its `InitialCreate` (pre-release) with its design-time factory on `new DbContextOptionsBuilder<T>().UsePlatformNpgsql(connectionString)`, and resets its local database; raw SQL that names tables or columns follows the new names.
- A BFF test project drops its own OpenID Connect stand-in for `FakeIdentityServer`; a service's test host sets its broker host to `TestBroker.UnreachableHost`.

## [1.13.0] - 2026-10-29

### Added

- **Readiness that checks something.** `/ready` runs the readiness checks the platform registrations add for what they wire: the database (`AddPlatformDbContext` — a `SELECT 1` on a fresh connection of its own, outside the pool; `AddPlatformDatabaseCheck(connectionString)` for a DbContext registered another way), Redis (`AddPlatformRedis` — a PING) and the message bus (MassTransit's own bus check). Every check is bounded by a 3-second timeout (`HealthCheckExtensions.CheckTimeout`), enforced on the platform's side, so a dependency that hangs cannot hang the probe. The answer is 200 with each check's status — `ready`, or `degraded` while a soft dependency fails — or 503 `General.ServiceUnavailable` naming the checks when a hard one fails. `AddPlatformWeb` registers the health check service. `/health` (liveness) still checks nothing, so a dependency outage never makes an orchestrator restart a healthy process. Proven against real containers that are stopped, paused and brought back.
- **The broker is a soft dependency.** A failing bus is reported `Degraded` — visible in `/ready` — and the service stays ready: it still serves its HTTP traffic while published events wait in the outbox, and taking every service out of rotation for a broker outage would turn one failure into a platform-wide one.

### Fixed

- **`/ready` answered 500** in every service that did not register health checks itself — the health check service was never registered — and checked nothing in any case.
- **The process endpoints were not anonymous.** Under a fallback authorization policy (a service that requires a user by default) `/health` and `/ready` answered the orchestrator 401, and so did the Development OpenAPI document. They are now anonymous, like `/version`.

### Upgrade notes

- A service with its own readiness checks for the database or the bus drops them: the platform adds them. A DbContext registered without `AddPlatformDbContext` gets `services.AddHealthChecks().AddPlatformDatabaseCheck(connectionString)`.
- `Platform.Shared.Caching` references `Microsoft.Extensions.Diagnostics.HealthChecks`.

## [1.12.0] - 2026-10-28

No changes: the same commit as 1.11.0. The release script ran a second time by accident and tagged the released commit again, so the 1.12.0 packages are identical to 1.11.0. Published versions are immutable, so 1.12.0 stays; the services keep consuming 1.11.0, and the next release is 1.13.0. The release scripts now refuse to tag a commit that is already released or that lacks its release notes.

## [1.11.0] - 2026-10-28

### Added

- **One error list for the frontend.** Every `errors` list is a list of `ProblemError` `{ field, code, message, params }`, the same on every path. Request validation: `field` is the camelCase path the client sent (`lines[0].quantity`), `code` is `Validation.<Rule>` for a built-in FluentValidation rule or the rule's own `WithErrorCode`, `params` are the rule's placeholder values (never the user's own input). A multi-error `Result` lists its errors in the same shape.
- **Every error answers with a body.** A request the framework cannot bind — malformed JSON, a value of the wrong type, an unknown enum member, a missing body, a wrong content type — is a 400/415 problem (`General.BadRequest`, with the JSON field path) in every environment: `AddPlatformWeb` makes Minimal APIs throw `BadHttpRequestException` (it was an empty 400, and a 500 in Development). `UsePlatformWeb` adds status-code pages, so a bodyless 401/403/404/405/429/503 (an authentication challenge, an unknown route, the rate limiter, `Results.StatusCode`) is a problem with an `errorCode` for its status and the `traceId`. Error bodies are `application/problem+json`.
- `UpstreamException` (Kernel): an external dependency failed → 502 `General.UpstreamFailure` with `params.dependency`; the dependency's own message stays in the log.
- A rate-limit rejection carries `Retry-After`.
- `ValidationBehavior` (Infrastructure), registered by `AddPlatformBehaviors` right after logging: runs every validator of a request one after another (each with its own context) and throws one `ValidationException` with all their failures.
- **Configurable consumer retries** (`Messaging:Retry` — `Enabled`, `Intervals`; default 1 s, 5 s, 15 s), applied to every receive endpoint by both bus entry points. A `DomainException` is not retried; an invalid ladder stops the service at startup. Proven on a real RabbitMQ.
- `AddPlatformMassTransitConsumers`: the bus entry point for a consumer-only service (no outbox), with the same JSON policy, endpoint naming, retries and tracing as `AddPlatformMassTransit`.
- **`Platform.Shared.Testing`**, a test-only package: `TestLog` (a quiet Arrange / Act / Assert step log), `AddPlatformTestLogging` (a quiet test host), `Eventually` (wait for an asynchronous outcome).

### Changed

- **Call `UsePlatformWeb` first** after `Build()` (right after `UsePlatformRequestLogging`): the error middleware covers only what runs after it.
- **Breaking for HTTP clients that parsed the old validation `errors` dictionary** (PascalCase command property → messages): it is the list above. The field names are now those of the request, camelCased.
- `LoggingBehavior` logs an expected rejection (validation, a domain rule) as a Warning instead of an Error.
- `Platform.Shared.Infrastructure` references FluentValidation; `Platform.Shared.Messaging` references `OpenTelemetry.Extensions.Hosting`.

### Fixed

- **A consumer's events left before its commit.** Events raised by aggregates inside a consumer went straight to the broker during `SaveChanges`, so a failed commit still announced the change, and a redelivered message was processed again. `AddPlatformMassTransit<TContext>` now puts the consumer outbox (`UseEntityFrameworkOutbox<TContext>`) on every endpoint: the events leave only on commit, and the inbox consumes a redelivered message (same `MessageId`) once.
- **The trace died at the broker.** Without a listener MassTransit started no activity, so a consumer ran without the publisher's trace (no `TraceId` in its logs, an empty one in the events it publishes). The bus entry points register MassTransit's activity source with OpenTelemetry, sampling always (the request activity ASP.NET starts for its logs is unrecorded), with no exporter.
- **No consumer had retries**: a transient failure sent the message straight to `_error`. See the configurable retries above.

### Deprecated

- `PlatformConsumerDefinition`: it was never applied and did not do what it described. Every endpoint gets the retry policy from the bus entry points. Removed in 2.0.

### Upgrade notes

- Remove a service's own copy of `ValidationBehavior` and its registration (`AddPlatformBehaviors` now registers it; with both, every request is validated twice).
- Move `app.UsePlatformWeb()` to right after `app.UsePlatformRequestLogging()`.
- Add a `Messaging:Retry` section to `appsettings.json`; a consumer-only service moves to `AddPlatformMassTransitConsumers`.

## [1.10.0] - 2026-10-27

### Changed

- **Explicit nulls in the platform JSON policy.** `PlatformJson` now writes null properties explicitly (`"field": null`) instead of omitting them, on every channel that uses the policy — HTTP, the message bus, SignalR, the Redis cache and any component injecting the shared options. A nullable property is therefore always present, matching the schemas generated from the C# contracts (`T | null`, required). The value is set explicitly, so it also overrides a framework-owned default that skips nulls. Readers are unaffected: a missing property and an explicit `null` deserialize the same way, so messages and cache entries written by 1.9.0 stay readable.

## [1.9.0] - 2026-10-27

### Added

- **Unified platform JSON policy.** `PlatformJson` (Kernel) holds the one canonical policy — camelCase names, case-insensitive reads, nulls omitted on write, enums as strings — and `PlatformJsonPolicy` captures it plus an application's central override. `AddPlatformJson(configure)` (Web) registers the policy and one shared `JsonSerializerOptions` singleton (inject it wherever JSON is (de)serialized) and applies the same policy to Minimal API JSON; `AddPlatformJsonProtocol()` applies it to SignalR's JSON hub protocol. Options are configured centrally at registration, never baked into a component.

### Changed

- `AddPlatformMassTransit` configures the bus serializer from the registered `PlatformJsonPolicy` (falls back to the defaults when `AddPlatformJson` was not called). Wire-compatible: enums are now written as strings, but readers still accept numbers.
- `RedisPlatformCache` serializes with the injected `JsonSerializerOptions` instead of its own `JsonSerializerDefaults.Web`; `AddPlatformRedis` registers the defaults as a fallback. Entries written by the previous version stay readable. `Platform.Shared.Caching` now references `Platform.Shared.Kernel`.

## [1.8.0] - 2026-10-26

### Added

- **Typed error contract (i18n-ready).** `DomainErrorKind` (Kernel) classifies every domain error — `Conflict`/`Validation`/`NotFound`/`Forbidden`/`Unauthorized` — without the domain knowing anything about HTTP; `Error` and `DomainException` now carry it. `Platform.Shared.Web` maps the kind to the HTTP status in ONE place and renders RFC 7807 `ProblemDetails` with a machine-readable `errorCode`, a flat `params` dictionary, and a `traceId`. New `ResultExtensions.ToProblem(this Result/Result<T>, HttpContext)` so endpoints returning a `Result` emit the exact same envelope as a thrown `DomainException`.

### Changed

- The centralized `IExceptionHandler` now derives the HTTP status from `DomainException.Kind` instead of inferring it from the error-code string (no more suffix matching). The response `traceId` is now the W3C `Activity.Current` trace id, so it correlates with the `TraceId` written to the Seq logs (was the connection-level request id).

## [1.7.0] - 2026-10-25

### Changed

- **`Platform.Shared.Contracts` holds the generic `IntegrationEvent` envelope only:** the concrete integration events
  of a product belong in that product's own contracts package, which references this one for the envelope.

## [1.6.12] - 2026-10-22

### Added

- `RedisPlatformCache` logs cache hits and misses at `Debug` level (`Cache hit/miss for key {CacheKey}`), so cache activity is visible in Seq during development without adding noise in production. No behavioural change; `ILogger<RedisPlatformCache>` is resolved from DI.

## [1.6.11] - 2026-10-21

### Changed

- `CacheKey.Of` no longer prepends a product root — keys are now `{service}:{entity}:…`. A product root belongs to the product, not to the generic library; a separate Redis per product/environment makes a cross-product root unnecessary.

## [1.6.10] - 2026-10-21

### Added

- `CacheKey` in `Platform.Shared.Caching`: builds colon-delimited namespaced cache keys in one place, so every key in the shared Redis is consistently namespaced and collision-free. Services wrap it in their own type-safe key factories.

## [1.6.9] - 2026-10-21

### Added

- `Platform.Shared.Caching`: new package with shared Redis plumbing. `AddPlatformRedis(IConfiguration)` registers one pooled `IConnectionMultiplexer`, an `IDistributedCache` over the same connection, and a typed read-through `IPlatformCache` (JSON get / set / get-or-set / remove). For sorted sets, counters or pub/sub, inject `IConnectionMultiplexer` directly.
- `ICacheEvictionCollector` (in `Platform.Shared.Caching`) + `CacheInvalidationBehavior` (in `Platform.Shared.Infrastructure`), enabled via `AddPlatformBehaviors(withCacheInvalidation: true)`: command handlers collect cache keys to evict, and the behavior flushes them after the command commits (registered outside `SaveChangesBehavior`), so eviction never races the commit. Flushing is best-effort — failures are logged, not thrown (entries expire by TTL regardless).
- `MapPlatformVersion()` in `Platform.Shared.Web`: standard `GET /version` endpoint returning `{ service, version, commit, buildTimeUtc, environment }`, built once at startup from the entry assembly's `AssemblyInformationalVersion` (stamped by CI as `<version>+<gitSha>`). Public operational metadata alongside `/health`; an operations overview can fan these out across services to show which versions run together.

## [1.6.0] - 2026-10-15

### Added

- `RateLimitingExtensions` in `Platform.Shared.Web`: `AddPlatformRateLimiting(IConfiguration)` + `UsePlatformRateLimiting()`. A global fixed-window limiter applies to write methods (POST/PUT/DELETE) on `/api` paths, keyed by authenticated user id (fallback: client IP). Limits are configurable via the `RateLimiting` section (`PermitLimit`, `WindowSeconds`) — never hardcoded.

## [1.5.3] - 2026-10-14

### Changed

- Bumped dependency versions: `Microsoft.*` 10.0.9 → 10.0.13, Serilog 4.2.0 → 4.4.0, Serilog.Sinks.Console 6.0.0 → 6.1.1, Serilog.Settings.Configuration 9.0.0 → 10.0.1, Serilog.Extensions.Hosting 9.0.0 → 10.0.0, OpenTelemetry.Extensions.Hosting 1.11.1 → 1.19.1, FluentValidation 11.11.0 → 12.2.0, Swashbuckle.AspNetCore 7.3.1 → 10.3.0, FluentAssertions 7.1.0 → 7.2.2, Testcontainers 4.2.0 → 4.16.0, NUnit.Analyzers 4.6.0 → 4.15.0.

## [1.5.2] - 2026-10-14

### Added

- `GlobalExceptionHandler` now logs every handled exception (Error for 5xx, Warning for 4xx) with the request method/path, so failures are observable in logs instead of being silently masked in the ProblemDetails response.

## [1.5.1] - 2026-10-14

### Fixed

- `MigrateWithAdvisoryLock()` no longer wraps `Migrate()` in an execution-strategy callback (which silently prevented migrations from applying). It now acquires a session-level advisory lock, calls `Migrate()` directly, and releases the lock in a `finally` block.

## [1.5.0] - 2026-10-14

### Fixed

- `MigrateWithAdvisoryLock()` no longer wraps `Migrate()` in an outer transaction (which caused `25P02: current transaction is aborted` because `Migrate()` manages its own transactions). It now uses a session-level advisory lock (`pg_advisory_lock`/`pg_advisory_unlock`) released explicitly, so migrations apply cleanly.

## [1.4.0] - 2026-10-13

### Changed

- **Message broker switched from Kafka to RabbitMQ.** `AddPlatformMassTransit<TContext>()` now configures `UsingRabbitMq` + `ConfigureEndpoints` instead of a Kafka rider. Rationale: MassTransit 8.3.4 (last Apache 2.0 version) does not support the transactional outbox with Kafka (Kafka outbox requires v9, which is commercial). RabbitMQ gives native Bus Outbox support on 8.3.4.
- `Platform.Shared.Messaging` now references `MassTransit.RabbitMQ` instead of `MassTransit.Kafka`.
- Producers no longer need explicit registration — publishing via `IPublishEndpoint` routes by message type through the exchange.

## [1.3.0] - 2026-10-12

### Added

- `LoggingExtensions` in `Platform.Shared.Web`: `ConfigurePlatformBootstrapLogger()` and `UsePlatformSerilog(WebApplicationBuilder)` — standard Serilog bootstrap + host wiring, so service `Program.cs` files stay thin.

## [1.2.0] - 2026-10-12

### Changed

- `AddPlatformInfrastructure()` now registers `AuditableInterceptor`, `SoftDeleteInterceptor`, `StateHistoryInterceptor` and a default `IDomainEventMapper` as **scoped** (were singletons — captive dependency on scoped `IPublishEndpoint`/`ICurrentUserProvider`).
- Replaced `OutboxInterceptor` with `DomainEventDispatcherInterceptor` + `IDomainEventMapper`: domain events are mapped to `IntegrationEvent` (envelope filled by the interceptor) and published via the MassTransit EF Bus Outbox.
- `AddPlatformMassTransit<TContext>()` replaces `AddPlatformKafka()`: wires `AddEntityFrameworkOutbox<TContext>(UsePostgres + UseBusOutbox)` + Kafka rider; removed `UsingInMemory` stub.
- `AddPlatformDbContext<TContext>()` replaces `UsePlatformDbContext<TContext>()`: single entry point that wires Npgsql + all interceptors.
- `SaveChangesBehavior` now constrained to `ICommand<TResponse>` (new Kernel marker) so queries never trigger persistence.

### Added

- `ICommand<TResponse>` marker in `Platform.Shared.Kernel` (no external dependencies).
- `IDomainEventMapper` / `NullDomainEventMapper` in `Platform.Shared.Infrastructure`.
- `DomainEventDispatcherInterceptor` in `Platform.Shared.Infrastructure`.

## [1.1.0] - 2026-08

### Added

- `LoggingBehavior` — MediatR pipeline behavior that logs entry/exit and duration of every Command/Query.
- `SaveChangesBehavior` — MediatR pipeline behavior that persists once after a command; handlers no longer call `SaveChangesAsync` themselves.

## [1.0.0] - 2026-07

### Added

- Initial release of all seven libraries:
  - `Platform.Shared.Kernel` — DDD building blocks (Entity, AggregateRoot, ValueObject, Result, Error, GuidV7).
  - `Platform.Shared.Contracts` — Kafka integration event contracts.
  - `Platform.Shared.Infrastructure` — EF Core interceptors (Audit, Outbox, StateHistory) and base configurations.
  - `Platform.Shared.Web` — ASP.NET Core helpers (ProblemDetails, Health Checks, Pagination).
  - `Platform.Shared.Security` — auth primitives (IUserContext, platform admin handler, JWT config).
  - `Platform.Shared.Messaging` — MassTransit/Kafka configuration helpers.
  - `Platform.Shared.Storage` — S3-compatible object storage abstraction.
- Migrated to .NET 10 (`net10.0`).
- Added unit tests for core building blocks.

[Unreleased]: https://github.com/platform-shared/platform-libs/compare/v1.41.0...HEAD
[1.41.0]: https://github.com/platform-shared/platform-libs/compare/v1.40.0...v1.41.0
[1.40.0]: https://github.com/platform-shared/platform-libs/compare/v1.39.2...v1.40.0
[1.39.2]: https://github.com/platform-shared/platform-libs/compare/v1.39.1...v1.39.2
[1.39.1]: https://github.com/platform-shared/platform-libs/compare/v1.39.0...v1.39.1
[1.39.0]: https://github.com/platform-shared/platform-libs/compare/v1.38.1...v1.39.0
[1.38.1]: https://github.com/platform-shared/platform-libs/compare/v1.38.0...v1.38.1
[1.38.0]: https://github.com/platform-shared/platform-libs/compare/v1.37.1...v1.38.0
[1.37.1]: https://github.com/platform-shared/platform-libs/compare/v1.37.0...v1.37.1
[1.37.0]: https://github.com/platform-shared/platform-libs/compare/v1.36.0...v1.37.0
[1.36.0]: https://github.com/platform-shared/platform-libs/compare/v1.35.0...v1.36.0
[1.35.0]: https://github.com/platform-shared/platform-libs/compare/v1.34.0...v1.35.0
[1.34.0]: https://github.com/platform-shared/platform-libs/compare/v1.33.1...v1.34.0
[1.33.1]: https://github.com/platform-shared/platform-libs/compare/v1.33.0...v1.33.1
[1.33.0]: https://github.com/platform-shared/platform-libs/compare/v1.32.0...v1.33.0
[1.32.0]: https://github.com/platform-shared/platform-libs/compare/v1.31.0...v1.32.0
[1.31.0]: https://github.com/platform-shared/platform-libs/compare/v1.30.0...v1.31.0
[1.30.0]: https://github.com/platform-shared/platform-libs/compare/v1.29.0...v1.30.0
[1.29.0]: https://github.com/platform-shared/platform-libs/compare/v1.28.0...v1.29.0
[1.28.0]: https://github.com/platform-shared/platform-libs/compare/v1.27.0...v1.28.0
[1.27.0]: https://github.com/platform-shared/platform-libs/compare/v1.26.0...v1.27.0
[1.26.0]: https://github.com/platform-shared/platform-libs/compare/v1.25.0...v1.26.0
[1.25.0]: https://github.com/platform-shared/platform-libs/compare/v1.24.0...v1.25.0
[1.24.0]: https://github.com/platform-shared/platform-libs/compare/v1.23.1...v1.24.0
[1.23.1]: https://github.com/platform-shared/platform-libs/compare/v1.23.0...v1.23.1
[1.23.0]: https://github.com/platform-shared/platform-libs/compare/v1.22.0...v1.23.0
[1.22.0]: https://github.com/platform-shared/platform-libs/compare/v1.21.0...v1.22.0
[1.21.0]: https://github.com/platform-shared/platform-libs/compare/v1.20.0...v1.21.0
[1.20.0]: https://github.com/platform-shared/platform-libs/compare/v1.19.0...v1.20.0
[1.19.0]: https://github.com/platform-shared/platform-libs/compare/v1.18.1...v1.19.0
[1.18.1]: https://github.com/platform-shared/platform-libs/compare/v1.18.0...v1.18.1
[1.18.0]: https://github.com/platform-shared/platform-libs/compare/v1.17.1...v1.18.0
[1.17.1]: https://github.com/platform-shared/platform-libs/compare/v1.17.0...v1.17.1
[1.17.0]: https://github.com/platform-shared/platform-libs/compare/v1.16.0...v1.17.0
[1.16.0]: https://github.com/platform-shared/platform-libs/compare/v1.15.0...v1.16.0
[1.15.0]: https://github.com/platform-shared/platform-libs/compare/v1.14.0...v1.15.0
[1.14.0]: https://github.com/platform-shared/platform-libs/compare/v1.13.0...v1.14.0
[1.13.0]: https://github.com/platform-shared/platform-libs/compare/v1.12.0...v1.13.0
[1.12.0]: https://github.com/platform-shared/platform-libs/compare/v1.11.0...v1.12.0
[1.11.0]: https://github.com/platform-shared/platform-libs/compare/v1.10.0...v1.11.0
[1.10.0]: https://github.com/platform-shared/platform-libs/compare/v1.9.0...v1.10.0
[1.9.0]: https://github.com/platform-shared/platform-libs/compare/v1.8.0...v1.9.0
[1.8.0]: https://github.com/platform-shared/platform-libs/compare/v1.7.0...v1.8.0
[1.7.0]: https://github.com/platform-shared/platform-libs/compare/v1.6.12...v1.7.0
[1.6.12]: https://github.com/platform-shared/platform-libs/compare/v1.6.11...v1.6.12
[1.6.11]: https://github.com/platform-shared/platform-libs/compare/v1.6.10...v1.6.11
[1.6.10]: https://github.com/platform-shared/platform-libs/compare/v1.6.9...v1.6.10
[1.6.9]: https://github.com/platform-shared/platform-libs/compare/v1.6.0...v1.6.9
[1.6.0]: https://github.com/platform-shared/platform-libs/compare/v1.5.3...v1.6.0
[1.5.3]: https://github.com/platform-shared/platform-libs/compare/v1.5.2...v1.5.3
[1.5.2]: https://github.com/platform-shared/platform-libs/compare/v1.5.1...v1.5.2
[1.5.1]: https://github.com/platform-shared/platform-libs/compare/v1.4.0...v1.5.1
[1.4.0]: https://github.com/platform-shared/platform-libs/compare/v1.3.0...v1.4.0
[1.3.0]: https://github.com/platform-shared/platform-libs/compare/v1.2.0...v1.3.0
[1.2.0]: https://github.com/platform-shared/platform-libs/compare/v1.1.0...v1.2.0
[1.1.0]: https://github.com/platform-shared/platform-libs/compare/v1.0.0...v1.1.0
[1.0.0]: https://github.com/platform-shared/platform-libs/releases/tag/v1.0.0
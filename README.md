<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset=".github/assets/mark-dark.svg">
    <img alt="" src=".github/assets/mark-light.svg" width="96" height="96">
  </picture>
</p>

# Platform Shared Libraries

Cross-cutting platform libraries (`Platform.Shared.*`) — reusable building blocks, interceptors, and helpers for .NET microservices. They provide capabilities, never domain features, and know no product. Published as NuGet packages to GitHub Packages with lockstep versioning.

## Libraries

| Package | Description | Dependencies |
|---|---|---|
| `Platform.Shared.Kernel` | DDD building blocks: Entity, AggregateRoot, ValueObject, Result, typed domain errors, DomainEvent, UUIDv7; the platform JSON policy; the list contract (`Paging`); `ITransientFailureClassifier`, `UpstreamException`; `TokenSubject` — a caller's account id read from its token | None |
| `Platform.Shared.Contracts` | The generic integration-event envelope (`IntegrationEvent`) | Kernel |
| `Platform.Shared.Validation` | The list rules for an application layer's validators, without ASP.NET | Kernel, FluentValidation |
| `Platform.Shared.Infrastructure` | EF Core interceptors (audit, soft delete, state history, the domain events' dispatch to the outbox), the platform's own mapping (every aggregate's `xmin`), MediatR behaviors, the database's registration, check, spans and metrics, reading lists, scheduled jobs | Kernel, Contracts, Caching, EF Core, MassTransit, Npgsql, MediatR, FluentValidation, Quartz, OpenTelemetry |
| `Platform.Shared.Web` | ASP.NET Core helpers: the error contract, health checks, rate limiting, forwarded headers, logging, spans and metrics, JSON policy wiring, OpenAPI, `/version` | Kernel, ASP.NET Core, FluentValidation, EF Core, Serilog, OpenTelemetry, Scalar |
| `Platform.Shared.Security` | Local JWT validation, `IUserContext`, `ClaimsPrincipal.HasScope`, the admin requirement | Kernel, ASP.NET Core Auth |
| `Platform.Shared.Messaging` | MassTransit/RabbitMQ entry points: outbox, inbox, retries, the trace across the broker | Kernel, Contracts, Infrastructure, MassTransit, OpenTelemetry |
| `Platform.Shared.Storage` | S3-compatible object storage: the service's buckets made at start, objects read with their type and ETag, removed by prefix | Kernel, AWSSDK.S3 |
| `Platform.Shared.Caching` | Redis plumbing: typed cache-aside, namespaced keys, after-commit eviction | Kernel, StackExchange.Redis, Polly.Core |
| `Platform.Shared.Bff` | A backend-for-frontend's mechanics: the sign-in (Authorization Code + PKCE; for an application that asks for it, a sign-in made anew each time, its identity token's time checked), a session in Redis behind a random secret in an HttpOnly cookie — its idle time renewed only by the person's requests, an optional cap from the sign-in — the access token refreshed in silence and attached to every proxied request, the CSRF header, sign-out with revocation that ends the identity provider's sign-in too, every session of an account ended at once, the key ring in Redis | Web, Security, Caching, OpenIddict client, YARP |
| `Platform.Shared.Testing` | Test projects only, never a service: quiet step logs, protocol stand-ins, list and schema checks, the pinned test images, the start of a service's test host | Kernel, NUnit, EF Core Relational, Testcontainers |
| `Platform.Shared.Build` | The build only, never a service: the shared checks of every project of a repository — the analyzers as errors, the C# style, the banned APIs, the dependencies of a service's layers, the pinned packages, the audit of vulnerable packages, the secret scanner's text rules | BannedApiAnalyzers |

## What a service gets

### Errors

`AddPlatformWeb` and `UsePlatformWeb()`; call `UsePlatformWeb()` first after `Build()`, right after `UsePlatformRequestLogging()`, because the error middleware covers only what runs after it. Every error status is an RFC 7807 problem with `errorCode` and `traceId`, and `errors` is one list of `ProblemError { field, code, message, params }`.

| Failure | Answer |
|---|---|
| FluentValidation | 400 `General.Validation`, under the request's own camelCase fields |
| A request that cannot be bound | 400 `General.BadRequest`: `Request.InvalidJson` under the field, `Request.InvalidValue` under the parameter |
| `DomainException` / a `Result` failure (`result.ToResponse(http)`) | By its `DomainErrorKind`: 404, 403, 401, 422, 409 |
| A unique-index violation / a lost `xmin` update | 409 `General.Conflict` / `General.ConcurrencyConflict` |
| `UpstreamException` | 502 `General.UpstreamFailure`, `params.dependency` naming it |
| A temporarily unavailable database, Redis or a timeout | 503 `General.ServiceUnavailable` + `Retry-After`; a client's registration declares its own transient failures with `ITransientFailureClassifier` |
| A request the client aborted — before its answer, or while an error answer was written | 499, no body, logged at Debug |

A request's body is at most 64 KB (`RequestLimits.DefaultBodyBytes`, Kestrel's limit set by `AddPlatformWeb`); a larger
one is a 413 `General.PayloadTooLarge` as it is read. A route that takes more declares it:
`.WithMetadata(new RequestSizeLimitAttribute(bytes))`, or a proxied route's `MaxRequestBodySize`. The 64 KB is a
default: a deployment that needs another limit for every route sets Kestrel's own key,
`Kestrel:Limits:MaxRequestBodySize`.

An endpoint answers a `Result` with `result.ToResponse(http)`: a success without a value is 204, one with a value 200
and the value, a failure the problem above. The answer is typed (`Results<NoContent, ProblemHttpResult>`,
`Results<Ok<T>, ProblemHttpResult>`), so the endpoint declares its success's body.

An enum in a query is declared `EnumName<T>`: only a member's exact name binds, and the OpenAPI document lists the names. A rejection (4xx) is one Warning without a stack; a 5xx keeps its stack.

One JSON policy on every channel — HTTP, the bus, SignalR, the cache (`PlatformJson`; `AddPlatformJson`,
`AddPlatformJsonProtocol`): camelCase, case-insensitive reads, nulls written, an enum by its name only and a number
only as a number — set over each framework's own defaults, so a number in quotes is a 400 `Request.InvalidJson` under
its field and the API document types a number `integer` alone.

### The API document

The process generates its OpenAPI document with ASP.NET Core's own generator, made the platform's by one call —
`builder.Services.AddOpenApi(options => options.UsePlatformDocument(title, description, tags))`, its name, what its API
serves and its own tags each with what it holds (the document's `info`, the version its build's), made by the process itself: the framework's
generator of XML comments describes the document only from a call in the project it compiles, and then a handler's
`<summary>`, `<remarks>` and `<param>` describe its operation, a record's `<summary>` and `<param>` its schema and members
(the process references `Microsoft.AspNetCore.OpenApi` directly, its handlers internal). A schema is named by its
type without the `Dto` suffix (`CursorPageOfOrder`), a query's `EnumName<T>` refers to `T`'s schema, a JSON value of
any shape (`JsonElement`) is no schema of its own — its member describes it — and two types of one name fail the
document; a body of bytes — a stream, a form's file — keeps the framework's schema (`Stream`,
`IFormFile`), which the platform describes; a member that may be null and is of another schema (a record, an enum) is
described at the member, as every other member is — the framework puts its comment beside the reference inside the
choice of null and that schema — and a type met only there (an enum) keeps its own description. The document names every
answer of a route:
its success by the type its typed result declares, and each error answer as the platform's problem —
`PlatformProblemDetails`, its entries `ProblemError`, each a schema of its own a client's generated types name. A route
declares the problems its domain may answer with the codes they carry
(`.ProducesError(StatusCodes.Status404NotFound, OrderErrors.NotFoundCode)`) — and those of the platform's it may meet
on the way, by their constants (`PlatformErrorCodes.ConcurrencyConflict` for a write a concurrent one overtook,
`PlatformErrorCodes.UpstreamFailure` for a dependency outside the platform) — and every error answer lists its codes —
`x-error-codes` and a line of its description, the platform's by status beside the route's own; the platform adds those
it gives any route by what the route is, read from its metadata as the pipeline reads it:

| A route that | Answers |
|---|---|
| binds a value from the request (a route value under a constraint never reaches binding) | 400 |
| requires a signed-in caller — its own policy or the fallback | 401 |
| requires more than a signed-in caller | 403 |
| takes a body | 413, 415 |
| is counted by a limiter — the platform's on `/api`, or its own | 429 |
| reaches a dependency (all but `/health` and `/version`) | 503 |

The platform's own routes are typed: `/health` (`LivenessReport`), `/ready` (`ReadinessReport`, or its 503 problem),
`/version` (`PlatformVersionInfo`) — named (`GetLiveness`, `GetReadiness`, `GetVersion`), described and tagged
`Platform`; a BFF's sign-in routes are tagged `Sign-in` (`PlatformApiTags`, both tags described in the document). Who
may call an operation is in the document: a bearer token where the process registers the `Bearer` scheme, a BFF's
session cookie and `X-CSRF` header (`PlatformApiSecurity` — a package's own way of proof), asked of every operation that
requires a caller. A list's parameters (`limit`, `before`, `after`, `sort`, `page`, `pageSize`, `q`) are described and
bounded by `ListLimits` on every route that takes them — a handler declares them as plain parameters (on .NET 10 an
`[AsParameters]` record's comments reach no parameter, and a validation attribute on one fails the document). `MapPlatformOpenApi` publishes the document (`/openapi/v1.json`) and the page that
reads it — Scalar, `/scalar/v1`, its assets the process's own and nothing sent outward (its telemetry, AI agent, MCP
integration and hosted client off) — anonymous, where the deployment says so — `Diagnostics:ApiDocument`, whatever its environment's name. A process's test
holds its document to the platform's one form — `ApiDocumentChecks`, under Testing below.

### Lists

- **Contract** (Kernel, `Paging`): `CursorPageRequest` → `CursorPage<T>` for a feed, `OffsetPageRequest` → `OffsetPage<T>` (`PageResult<T>` in Web) for a registry; `ListSortSpec` (the whitelist of a resource's sort fields), `PageCursor` (opaque, bound to its sort), `ListLimits` (`limit` and `pageSize` 1 to 100, `q` 3 to 100, a registry read by page down to `MaxOffsetRows` — 100 000 rows, `page × pageSize`), `ListErrorCodes`.
- **Validation** (`Platform.Shared.Validation`): `CursorPageRules<T>`, `OffsetPageRules<T>` (a page past the deepest row — `Validation.PageTooDeep` under `page`, its params naming `maxRows`), `ValidSearch()` — a bad request is a 400 under the field the client sent.
- **Reading** (Infrastructure): `ListSpec<TEntity>` maps the sort fields to members; `ToCursorPageAsync` reads by keyset with a row-value comparison, `ToOffsetPageAsync` by page, `ToOffsetQuery` is the same query unexecuted, for a service's index check.

### The database

`AddPlatformDbContext(configuration)` — the database `ConnectionStrings:Default` names; a missing or empty one stops the start, naming the key — and `UsePlatformNpgsql(connectionString)` (every name in snake_case; a design-time factory calls it too). `MigrateWithAdvisoryLock` runs the migrations under a lock held on one connection, after `PlatformDatabase` checks the database: UTF-8 and the built-in `C.UTF-8` collation (PostgreSQL 17+), or the service does not start. The migrations' history table is made first, as `Migrate` makes it: Npgsql learns whether it exists by reading it, and on an empty database that read was a failed command EF logged as an Error at every start. `Database.LockForTransactionAsync(key)` takes a transaction-level lock for "find or create". `UsePlatformNpgsql` maps by itself, as an EF Core convention, what every model needs (`PlatformMapping`): each aggregate root's optimistic concurrency on PostgreSQL's `xmin` — a save of a row changed since it was read fails — and the bound of an auditable entity's `CreatedBy` / `UpdatedBy`; no entity's configuration repeats them. A command's save looks for its changes once (`SaveChangesBehavior`), and the interceptors set what they stamp through the entity's entry.

### Settings

Every section a registration reads has a settings class checked at start: a missing or invalid value stops the start with the key's name, and nothing falls back to `localhost`.

`appsettings.json` holds the product's behaviour, the same everywhere; a deployment's environment — addresses, connection strings, secrets, keys — comes from its environment file, one JSON file shaped like `appsettings.json` that the deployment mounts into the container. `UsePlatformEnvironmentFile()`, called first after the builder is created, reads it from `/run/secrets/environment.json` as the last configuration layer, when it exists: a deployment without the keys it needs stops at the first one its settings' check misses. No behaviour hangs on the environment's name.

| Section | Class | Read by |
|---|---|---|
| `RateLimiting` | `RateLimitingOptions` | `AddPlatformRateLimiting`: writes and reads, each a limit of its own, per account — or, anonymous, per client network (`ClientNetworks`: an IPv6 client by its /64; `OfRequest` — a request naming no address is an error, never a key such requests share) |
| `ForwardedHeaders` | `TrustedProxiesOptions` | `UsePlatformWeb`: forwarded headers only from these proxies, none by default |
| `ObjectStorage` | `ObjectStorageOptions` | `AddPlatformObjectStorage(configuration, buckets)`: the address, the region requests are signed for, the keys; the service's buckets are created at start |
| `Auth` | `PlatformAuthOptions` | `AddPlatformSecurity(configuration)` |
| `RabbitMQ` | `BrokerOptions` | The bus entry points |
| `Messaging:Retry` | `ConsumerRetryOptions` | The bus entry points |
| `Messaging:Outbox` | `OutboxReadinessOptions` | The outbox's readiness check |
| `Scheduler` | `SchedulerOptions` | `AddPlatformScheduler` |
| `SlowRequests` | `SlowRequestOptions` | `LoggingBehavior` and the request log |
| `Diagnostics` | `DiagnosticsOptions` | `MapPlatformOpenApi` (`ApiDocument`: the API document and its page published) and the error handler (`StackTraces`: an exception's stack in its answer) — a deployment's environment, both off without it |

### Readiness and version

`/health` checks nothing; `/ready` runs the checks the registrations add, each bounded by `HealthCheckExtensions.CheckTimeout` (3 seconds), and answers 200 `ready`, 200 `degraded` while a soft dependency fails, or 503 listing the checks — each a `ReadinessCheck`, its name and a `ReadinessCheckStatus` (`Healthy`, `Degraded`, `Unhealthy`). Hard: the database (on a connection of its own), `AddPlatformRedis`. Soft: the broker, `AddPlatformRedisCache`, the outbox. A `DbContext` registered another way uses `AddPlatformDatabaseCheck(connectionString)`. A process that reports itself elsewhere too uses `HealthReport.ToReadinessReport()` (`ReadinessReport`) and `PlatformVersionInfo.FromAssembly`.

A container's health check, where the image has no shell and no HTTP tool: the image runs the service itself with `--healthcheck` (`HEALTHCHECK CMD ["dotnet", "<Service>.dll", "--healthcheck"]`, the exec form), and the service's first statement, `if (await ReadinessProbe.RunIfAskedAsync(args) is { } exitCode) return exitCode;`, asks the running process's `/ready` on the loopback (the port Kestrel listens on, from `ASPNETCORE_URLS` or `ASPNETCORE_HTTP_PORTS`) and exits 0 while it serves — ready or degraded — or 1, without building a host. With that `return`, the top-level program returns a value on every path: it ends with `return 0;`.

### Messaging

`AddPlatformMassTransit<TContext>(configuration, …)` (RabbitMQ, EF outbox, consumer inbox and outbox), `AddPlatformMassTransitConsumers<TContext>(configuration, …)` (a service that only consumes: the same inbox in its database, a redelivered message consumed once, and no bus outbox polling it) and `AddPlatformMassTransitConsumers(configuration, …)` (a process with no database: no inbox, so a redelivered message runs its consumer again — it takes only consumers that give the same result however many times they run). Every consumed message leaves one line, as an HTTP request does — its type, its id, how long it took, under the publisher's trace — at Information, a Warning past `SlowRequests:Threshold` (category `Platform.Shared.Messaging.ConsumeLog`); a failure is written once, by the bus. A consumer retries on `Messaging:Retry`: `Intervals`, at most a minute each, with **an empty or missing list meaning the default ladder** (1 s, 5 s, 15 s) and `Enabled = false` turning retries off. A `DomainException` is not retried; a message that exhausts its attempts publishes a `Fault` and goes to the endpoint's `_error` queue. Moved back from there once its cause is gone (RabbitMQ's shovel — the management UI's "Move messages" — keeps its id), it is handled again, once: the inbox keeps no mark of a delivery whose handling failed.

### Cache and sessions

Both read `ConnectionStrings:redis` (a missing or empty one stops the start) and register the same — the connection, `IDistributedCache` and `IPlatformCache`; they differ in what a failing Redis does to `/ready`: `AddPlatformRedis` makes the process unready (Redis holds what it cannot do without, sessions), `AddPlatformRedisCache` degraded (Redis is only a cache). The cache is best effort either way: a read is a miss, a write is skipped, each call is bounded by a timeout and a circuit breaker (Polly.Core). `IPlatformCache`, `CacheKey`, `ICacheEvictionCollector` (eviction after the commit: a handler collects the keys, the pipeline of `AddPlatformBehaviors` flushes them once the command has committed). An entry carries the shape of the type it was written as (read from the JSON policy's contract): a reader of another shape — another version of the service on the same Redis — or of an entry it cannot read takes a miss, so a key needs no version raised by hand. `GetOrSetAsync` caches nothing its source did not find (a `null` from the factory, `T` nullable there), nor a value a write of the key (`SetAsync`, `RemoveAsync`) replaced while it read: a write moves the key's generation on (`platform:cache-generation:{key}`, kept an hour after the last write), and the read-through caches only under the generation its miss noted — one script, so a single-node Redis.

### Security

`AddPlatformSecurity(configuration)` (an expired token is refused past 30 seconds, `PlatformAuthOptions.ClockSkew` — not JwtBearer's five minutes, which would double how long a revoked access gets through), `IUserContext` (`RequireUserId()` — the caller's account id from the token's subject, or a 401 when the token names none), `ClaimsPrincipal.HasScope` (the one reading of a token's scopes; `TokenSubject.Of` in Kernel — of its subject), `PlatformPolicies.Admin` (a signed-in caller refused an admin route leaves a Warning naming the route). Every route requires a signed-in caller unless it declares `.AllowAnonymous()`: `AddPlatformAuthorization` (which `AddPlatformSecurity` calls) sets the fallback policy, so a route that forgets its access is closed, not open; a host with a scheme of its own sets its own fallback after it. A public address — `Auth:Authority` here, a BFF's or the identity provider's own — is https, or plain http only when it is local (`localhost`, `*.localhost`, a loopback address): `PublicAddress` (Kernel) states the rule, and the address's scheme decides whether https is required, with no flag beside it.

### A backend-for-frontend

`AddPlatformBff(configuration, BffApplication)`, `UsePlatformBff()`, `MapPlatformBffSignIn()`, `MapPlatformBffProxy()`.
The application's definition names its Redis prefix and its cookie and says whether it requires an admin
(`RequiresAdmin`) and signs in anew each time (`SignsInAnewEachTime`: `/login` asks the identity provider for
`prompt=login` and keeps the sign-in's start in its state, and `/signin-oidc` refuses an identity token whose
`auth_time` is older — an OIDC client checks neither by itself). A session's idle time (`Bff:SessionSlidingExpiration`)
is renewed only by a person's request — not by one the app marks as its own (`X-Background: 1`,
`BffRequests.BackgroundHeader`), a hub's connection or a token's refresh; a cap from the sign-in
(`Bff:SessionAbsoluteExpiration`, none by default) ends it however it is used, and with a cap a proxied connection is
aborted once its session is gone, checked every `Bff:SessionCheckInterval`. The proxy attaches the session's access
token — refreshed within `Bff:RefreshWindow` of its expiry, one refresh per session in flight — and never forwards the
browser's `Cookie`, the session's secret among them. `BffAccountSessions.EndAllAsync` ends every session of an account
at once.

The BFF's API document says what its app calls: beside its own routes, every operation its proxy carries, under the path
the app calls — a catch-all route with a prefix removed (`PathRemovePrefix`) carries every operation under the rest of
its path, a route whose path a pattern sets (`PathPattern`) that pattern's operation, named there only. The services'
documents are read whenever the BFF's is generated, each where the proxy sends that service's requests: under its
address, its path included. Each operation asks for the session's cookie and on `/api` the CSRF
header, and names the BFF's answers on the way (no session, no CSRF header, its limit, an admin's refusal, a service it
cannot reach, its store down). A service whose document cannot be read fails the BFF's, as do an operation id held twice
and a schema or a tag of one name and two contents. Its page — Scalar, on the BFF's own host — calls them with the
browser's session, as the app does.

### Logging

`UsePlatformSerilog`: Serilog is the provider that writes, and the levels come only from `Logging:LogLevel`. A `[LoggerMessage]` parameter marked `[PersonalData]` is written masked. The sinks are Serilog's own configuration: `appsettings.json` names the console (`"WriteTo": { "Console": { "Name": "Console" } }`), and a deployment's environment adds Seq beside it (`"WriteTo": { "Seq": { "Name": "Seq", "Args": { "serverUrl": "…" } } }`); a Seq sink so named needs an absolute http or https `Serilog:WriteTo:Seq:Args:serverUrl` — without it the service does not start, naming the key. `LoggingBehavior`: a request's entry at Debug, a command's end at Information, a query's at Debug, slower than `SlowRequests:Threshold` a Warning, a refusal through the `Result` it returns a Warning naming its codes; a request that throws ends there with a Debug line, as what hosts it writes the failure once (the HTTP error handler: a rejection as a Warning naming its code, a fault as an Error with its stack) — EF Core's own lines of a failed command and a failed save come at Debug for the same reason (`UsePlatformNpgsql`), so a write a unique index refuses, answered as a conflict, writes no Error. The request log (`UsePlatformRequestLogging`) writes a request at Information, a slow one as a Warning, a 5xx as an Error and a probe that answers (`/health`, `/ready`) at Debug — each only at a level `Logging:LogLevel` lets through for its category, `LoggingExtensions.RequestLogCategory` (`Serilog.AspNetCore.RequestLoggingMiddleware`), as for any other: at the default of Information no probe that answers is written, and the category at Warning keeps only the slow and the failed.

### Spans and metrics

`AddPlatformWeb` traces the process (OpenTelemetry): every request is a trace — a probe none —, its outgoing HTTP calls
spans of it; each platform registration adds the spans of what it wires — the database's commands
(`AddPlatformDbContext`, Npgsql's own instrumentation), the bus's sends and consumes, a job's run. A trace begins at a
piece of work — a request, a consumed message, a job's run —, never at a call made outside one (a background poll: the
outbox's delivery, the scheduler's check-in, a log sink's batch), and under a parent the parent decides. The meters: the
runtime's (processor time, memory, the collector, the thread pool), the requests', Kestrel's connections', the outgoing
calls', the database's, the bus's. A deployment's environment names the receiver, `Telemetry:Endpoint`
(`TelemetryOptions`): the base address of an OTLP/HTTP receiver, each signal's path appended (`/v1/traces`,
`/v1/metrics`) — Seq's is `http://<seq>/ingest/otlp`; the metrics go as deltas once a minute, the spans name the process
as its logs do (`Application`). Without it nothing is shipped; a value that is no absolute http or https address stops
the start, naming the key.

### Scheduled jobs

`AddPlatformScheduler(configuration).AddJob<TJob>(name)` on Quartz.NET: the scheduler's name `Scheduler:Name` (required — a missing one stops the start, naming the key), cron under `Scheduler:Jobs:{name}:Cron`, the store and run history in the service's database (`ConnectionStrings:Default`, `qrtz_*`), clustered. Every run of every job on it — a library's too — is a trace of its own (Quartz's activity source, registered with OpenTelemetry), so the run's lines and the events it publishes carry one trace id; a middleware around each run logs its end with the duration at Information, its start at Debug and a failure at Error with its exception (`JobLoggingMiddleware`), all under that trace.

### Testing

`TestLog`, `AddPlatformTestLogging`, `Eventually`; `FakeServer` (a test's stand-in for a server on a free port of the loopback — a subclass maps its routes, `StartAsync` starts it and reads its address); `FakeIdentityServer` (one such, an OIDC authority on a real port: the code flow, refresh, revocation, the end session endpoint; a test chooses the tokens it issues, an authorization's error, when a refresh answers and when the account signed in — the identity token's `auth_time` — and reads the prompt each authorization asked); `TestBroker.UnreachableHost`; `TestImages` (the pinned PostgreSQL, Redis, RabbitMQ and Garage images), `TestPostgres.Builder()` and `TestObjectStorage` (an S3-compatible store for a test); `ListChecks.AssertIndexedAsync` (the named index serves the query), `ListChecks.WalkAsync` (a feed under writes). A service's test host: `ServiceTestContainers.StartAsync` (its PostgreSQL and Redis), `UsePlatformTestHost` (the Testing environment, those stores, no broker, an identity provider address nothing calls, the API document published, quiet logs), `AddPlatformTestAuthentication` with `HttpClient.SignedInAs` (sign-in by request header), `SchemaChecks.ShadowProperties` (a column no code sets), `SettingsChecks.EnvironmentKeysIn` (the keys of `appsettings.json` beyond the product's behaviour), `RouteAccess.Of` (every route of a started host, by method, with the access it declares — the routes anyone may call and the policies each names), `ShouldBeNone()` (a list of problems fails naming every one), `ApiDocumentChecks` (`ReadAsync` a started host's API document, `ProblemsOf` it — one form for every process: `info` whole and every tag described; every operation under one tag, named by an operation id of its own in PascalCase, summed up by a short phrase, each parameter and its body described; a success, its JSON body a named type — another media type, an image, is a body of its own type; every error answer the platform's problem naming its codes, each `Area.Reason`; an operation answering 401 naming how a caller proves itself; every schema a type's name without `Dto`, it and each member described; no description only repeating its name or naming a member by its C# signature; `MissingAnswers` — the codes each operation, by its method and path, was expected to name under each status and does not), `ShouldBeProblemAsync` and `ShouldAllBeProblemsAsync` (an error answer, or each of several, has the status, the error code and a trace id — a status alone passes on a route that does not exist), `AddPlatformTestRemoteAddress` (the address every request of a test host comes from).

### Shared checks

A repository references `Platform.Shared.Build` once, in its `Directory.Packages.props`:
`<GlobalPackageReference Include="Platform.Shared.Build" Version="…" />`. Every project then builds with the .NET
analyzers at their recommended set and code style in the build, every warning an error; the C# style (a namespace
file-scoped and every statement's body in braces — errors; `var` and a primary constructor — suggested), so a
repository's `.editorconfig` keeps the editor's settings alone (the indent, the line ends, the charset, the whitespace) and
a value it still sets wins over the package's; the banned APIs
(`BannedSymbols.txt` — code, not tests; `BannedSymbols.Layers.txt` — a project named `*.Domain` or `*.Application`); a
check of its references (`PSB0001` a package the platform does not use, `PSB0002` a layer reaching past the dependency
rule, `PSB0003` a license-pinned package at another version); NuGet's audit of vulnerable packages, transitive ones
included, a vulnerability of any severity failing the restore. What a restore or an editor reads the repository holds
itself, since neither reads a package, and the build checks it is there: its `Directory.Packages.props` sets the
restore's settings (`PSB0004` otherwise) —

```xml
<PropertyGroup>
  <NuGetAudit>true</NuGetAudit>
  <NuGetAuditMode>all</NuGetAuditMode>
  <NuGetAuditLevel>low</NuGetAuditLevel>
  <WarningsAsErrors>$(WarningsAsErrors);NU1901;NU1902;NU1903;NU1904</WarningsAsErrors>
  <CentralPackageVersionOverrideEnabled>false</CentralPackageVersionOverrideEnabled>
</PropertyGroup>
```

— and its `.editorconfig` is the package's `build/editorconfig`, the same text in every repository (`PSB0005`
otherwise). A project that ships as a package says so — `<PlatformPublicApi>true</PlatformPublicApi>` — and every public
type and member of it is then described: an undescribed one is an error (CS1591), and so is a parameter its member's
description leaves out (CS1573); in any other project neither is — a handler describes the values of its operation, not
the services it takes. A project with ASP.NET Core's generator of the API document's comments gives it the platform's
packages' XML documentation too — the generator reads only its project references' by itself — so the platform's types
(the problem, a page, the probes' reports) are described in the process's document. A test project (`IsTestProject`) may take a random id and the current time and names its tests with
underscores. The secret scanner's rules are `gitleaks/platform.toml` of the package (its path — the property
`PlatformGitleaksConfig`): gitleaks runs once from the repository's root with it, and it extends the repository's own
`.gitleaks.toml` (gitleaks' defaults and the repository's exceptions); a line holding such text on purpose ends with
`gitleaks:allow`. A setting read through the configuration's indexer cannot be banned by the analyzer and is left to
review. `tests/Platform.Shared.Build.Fixtures` holds a project per rule, which `GateTests` builds.

## Build

```bash
dotnet build
dotnet test
```

## Publish

A change comes in from a feature branch by a pull request to `develop`; a release is a pull request from `develop` to
`main` that raises the version — `<VersionPrefix>` in `src/Directory.Build.props`, one for every package — and carries
its section of `CHANGELOG.md`. Its merge has CI pack and publish all packages to GitHub Packages with that version and
the attestation of their build (`gh attestation verify <the package's file> --owner platform-shared`), tag
the merge `vX.Y.Z` and make the version's release page on GitHub — its section of `CHANGELOG.md`, where the packages
are, the changes since the version before. A version already released, one not above the last, one without a
changelog section or one whose release before never ran publishes nothing.

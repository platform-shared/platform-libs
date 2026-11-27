# platform-libs — AI Agent Instructions

## Project Type
**.NET 10 Shared Library repository** — publishes NuGet packages to GitHub Packages.

## Purpose
Cross-cutting platform libraries (`Platform.Shared.*`) — reusable capabilities (base classes, interceptors, helpers) for .NET microservices. Provides capabilities, never domain features. Product-agnostic: product-specific integration events live in each product's own contracts package, not here.

## Technology Stack
- **Runtime:** .NET 10, C# 14
- **Persistence:** EF Core 10, Npgsql (PostgreSQL 18; 17 at least — the built-in `C.UTF-8` collation), xmin concurrency
- **Messaging:** MassTransit 8.3.4 + RabbitMQ (Transactional Outbox)
- **CQRS:** MediatR 12.4.1 (commands/queries only, NOT notifications)
- **Caching:** Redis via StackExchange.Redis
- **Storage:** AWSSDK.S3 3.7.412 (the S3 API, any S3-compatible storage; Garage in the tests — `TestObjectStorage`)
- **Validation:** FluentValidation 12.2
- **Logging:** Serilog as the provider of the Microsoft.Extensions.Logging factory, with the .NET redaction (`Microsoft.Extensions.Compliance.Redaction`) masking classified data
- **Resilience:** Polly.Core (the Redis cache's timeout and circuit breaker)
- **Scheduling:** Quartz.NET 4 (Apache 2.0) — a persistent, clustered store in the service's database
- **Testing:** NUnit 4, FluentAssertions 7.2.2, Testcontainers (PostgreSQL, Redis, RabbitMQ), `Microsoft.Extensions.Diagnostics.Testing` (`FakeLogger`)
- **CI/CD:** GitHub Actions — the checks (gitleaks over the commits they check, with the platform's text rules from their source extending `.gitleaks.toml`; the build under the shared checks, the format gate, the tests) on every push to `main`, where this repository works, and on a pull request (`pr-pipeline.yml`); a `v*` tag → NuGet push to GitHub Packages (lockstep versioning), then the version's release page on GitHub from its `CHANGELOG.md` section (a tag without one publishes nothing)
- **License-pinned — do NOT upgrade:** MassTransit 8.3.4, MediatR 12.4.1, FluentAssertions 7.2.2, AWSSDK.S3 3.7.412

## Libraries & Dependencies
| Library | Depends On | Key Contents |
|---|---|---|
| `Platform.Shared.Kernel` | None | Entity, AggregateRoot, ValueObject, IDomainEvent, Result, Error, ICurrentUserProvider, DomainException + DomainErrorKind, UpstreamException, ITransientFailureClassifier, SlowRequestOptions (`SlowRequests`), GuidV7, IAuditable, ISoftDeletable, IStatefulEntity, ICommand; PlatformJson + PlatformJsonPolicy (the one JSON policy; an enum by its name only, never a number); the list contract (`Paging`: CursorPageRequest / OffsetPageRequest, CursorPage / OffsetPage, ListSortSpec, PageCursor, ListLimits — `limit` and `pageSize` 1..100, `q` 3..100 — and ListErrorCodes); `PublicAddress` (a public address is https, or plain http only when it is local) |
| `Platform.Shared.Contracts` | Kernel | The generic `IntegrationEvent` envelope only (EventId / OccurredAtUtc / TraceId / CorrelationId) |
| `Platform.Shared.Validation` | Kernel + FluentValidation | The list rules for an application layer's validators, no ASP.NET: CursorPageRules / OffsetPageRules, `ValidSearch()` — a bad request is a 400 under the field the client sent |
| `Platform.Shared.Infrastructure` | Kernel + Contracts + Caching + EF Core + MassTransit + Npgsql + MediatR + FluentValidation + Quartz | `AddPlatformInfrastructure` (the interceptors and the clock — a `TimeProvider` unless one is registered first; called before `AddPlatformDbContext`, which resolves them), Interceptors (Auditable, SoftDelete, StateHistory, DomainEventDispatcher), IDomainEventMapper, the platform's own mapping (`PlatformMapping` — an EF convention `UsePlatformNpgsql` brings: every aggregate root's `xmin` concurrency token, the bound of an auditable entity's `CreatedBy` / `UpdatedBy`), MigrateWithAdvisoryLock, `AddPlatformDbContext(configuration)` (the database of `ConnectionStrings:Default`, checked at start, and its readiness check) and `UsePlatformNpgsql` (snake_case names, the platform's mapping); MediatR behaviors via `AddPlatformBehaviors` (LoggingBehavior — entry at Debug, a command's end at Information, a query's at Debug, slower than `SlowRequests:Threshold` a Warning, a refusal through its `Result` a Warning naming its codes, a throw a Debug line only — its host writes the failure once; ValidationBehavior, CacheInvalidationBehavior, SaveChangesBehavior — a command is one transaction, opened before its handler, its changes looked for once); lists (`ListSpec`, `ToCursorPageAsync`, `ToOffsetPageAsync` / `ToOffsetQuery`); `Database.LockForTransactionAsync(key)` (a transaction lock by key, for "find or create"); scheduled jobs on Quartz.NET (`AddPlatformScheduler(configuration).AddJob<TJob>(name)`, cron under `Scheduler:Jobs`, clustered, the store and run history in the service's database); `[PersonalData]` (a log method's parameter written masked) |
| `Platform.Shared.Web` | Kernel + ASP.NET Core + FluentValidation + EF Core + Serilog + Swashbuckle | GlobalExceptionHandler (IExceptionHandler → ProblemDetails with errorCode/params/traceId; a transient failure → 503 + `Retry-After`, a unique violation → 409, an upstream failure → 502, a client abort → 499), a request's body at most 64 KB unless its route declares more (`RequestLimits`; Kestrel's limit, set by `AddPlatformWeb` as a default that Kestrel's own key `Kestrel:Limits:MaxRequestBodySize` overrides; a larger body → 413), a wrong query value named under its parameter (`Request.InvalidValue`), `EnumName<T>` (an enum in a query: only a member's exact name, read at binding), ResultExtensions.ToProblem, PageResult, health checks (`/health`, `/ready` with `ReadinessReport`), OpenAPI, forwarded headers from trusted proxies only (`TrustedProxiesOptions`, `ForwardedHeaders`), RateLimitingExtensions (writes and reads, each its own limit — `RateLimitingOptions`, `RateLimiting`), LoggingExtensions (Serilog as the provider: levels only from `Logging:LogLevel`, classified data masked, the request log — slow as a Warning, 5xx as an Error, a probe that answers at Debug; in Production the Seq sink's address, `Serilog:WriteTo:Seq:Args:serverUrl`, required), `AddPlatformJson` / `AddPlatformJsonProtocol`, `MapPlatformVersion` (`GET /version`, `PlatformVersionInfo`), `ReadinessProbe` (`--healthcheck`: the process asks a running one's `/ready` on the loopback and exits 0 or 1 — a container's health check without a shell), `UsePlatformEnvironmentFile` (the deployment's environment file, the last configuration layer; required in Production) |
| `Platform.Shared.Security` | Kernel + ASP.NET Core Auth | `AddPlatformSecurity(configuration)` (local JWT validation against the `Auth` section — `PlatformAuthOptions`; the authority's scheme decides whether its metadata needs https, plain http only for a local one), IUserContext (`RequireUserId()` — the caller's account id from the token's subject, or a `DomainException` of kind `Unauthorized`: a 401), `ClaimsPrincipal.HasScope` (the one reading of a token's scopes), `platform.admin` requirement + handler, `PlatformPolicies.Admin`; `AddPlatformAuthorization` — every route requires a signed-in caller unless it declares `.AllowAnonymous()` (the fallback policy; a host with a scheme of its own sets its own after it) |
| `Platform.Shared.Messaging` | Kernel + Contracts + Infrastructure + MassTransit + RabbitMQ + OpenTelemetry | `AddPlatformMassTransit<TContext>(configuration, …)` (RabbitMQ + EF outbox, consumer inbox/outbox, the outbox's readiness check), `AddPlatformMassTransitConsumers<TContext>(configuration, …)` (a service that only consumes: the inbox in its database, no bus outbox); both: the broker from `RabbitMQ:Host` (`BrokerOptions`), retries from `Messaging:Retry`, the trace through the broker, the platform JSON policy |
| `Platform.Shared.Storage` | Kernel + AWSSDK.S3 | IObjectStorageClient, S3ObjectStorageClient, `AddPlatformObjectStorage(configuration, buckets)` (the `ObjectStorage` section — `ObjectStorageOptions`; a service names its own buckets and folders) |
| `Platform.Shared.Caching` | Kernel + StackExchange.Redis + Polly.Core | `AddPlatformRedis` and `AddPlatformRedisCache` — one registration (the connection, `IDistributedCache`, `IPlatformCache`), told apart by what a failing Redis does to readiness: unready (a session store needs it) or `degraded` (only a cache), IPlatformCache (typed cache-aside; an entry carries its type's shape — `CacheShape`, from the JSON policy's contract — and a reader of another shape or of an unreadable entry misses; `GetOrSetAsync` never caches a `null` from its factory, nor a value a write of the key — `SetAsync`, `RemoveAsync` — replaced while it read: the key's generation, `platform:cache-generation:{key}`, single-node Redis), CacheKey, ICacheEvictionCollector (after-commit eviction) |
| `Platform.Shared.Bff` | Web + Security + Caching + OpenIddict client + YARP | A backend-for-frontend's mechanics: `AddPlatformBff(configuration, BffApplication)` (the `Bff` and `Platform` sections checked at start; Redis with the session store and the Data Protection key ring; the token service; the session as the default scheme, required everywhere — with `PlatformAdminRequirement` when the application requires an admin; the OpenIddict client — Authorization Code + PKCE, the refresh grant; the reverse proxy with `TokenPropagationTransform`), `UsePlatformBff` (authentication, authorization, `CsrfHeaderMiddleware`), `MapPlatformBffSignIn` (`/login`, `/signin-oidc`, `/logout`), `MapPlatformBffProxy` (`SessionAccessTokenMiddleware` first); `BffSession` behind `SessionSecret` (the cookie carries a random secret, Redis its SHA-256); an access token's expiry from `expires_in`, else the token's `exp`, else an upstream failure; one refresh per session in flight (`SessionRefreshes`) |
| `Platform.Shared.Testing` | Kernel + NUnit + EF Core Relational + Testcontainers | Test projects only, never a service: TestLog, `AddPlatformTestLogging`, Eventually, `FakeIdentityServer` (an OIDC authority: the code flow with a signed identity token, refresh, revocation; a test chooses the access tokens it issues), `TestBroker.UnreachableHost`, `TestImages` (the pinned PostgreSQL, Redis, RabbitMQ and Garage images) and `TestPostgres.Builder()` (a test cluster created as the platform's database), `TestObjectStorage` (an S3-compatible store for a test), ListChecks (`AssertIndexedAsync` — the named index serves the query; `WalkAsync` — a feed under writes), `ServiceTestContainers` (a service's PostgreSQL and Redis), `UsePlatformTestHost` (the start of its test host; an identity provider address nothing calls), `AddPlatformTestAuthentication` + `SignedInAs` (sign-in by request header), `SchemaChecks.ShadowProperties`, `SettingsChecks.EnvironmentKeysIn` (the environment keys a committed `appsettings.json` holds), `RouteAccess.Of` (every route of a started host by method, with whether it allows anonymous callers and the policies it names), `ShouldBeNone()` (a list of problems fails naming every one), `ShouldBeProblemAsync` / `ShouldAllBeProblemsAsync` (an error answer — or each of several — has the status, the error code and a trace id), `AddPlatformTestRemoteAddress` (a test host's requests from one address) |
| `Platform.Shared.Build` | BannedApiAnalyzers | No assembly — the shared checks a repository references once for every project (`GlobalPackageReference`): `build/` — props (analyzers at the recommended set, code style in the build, warnings as errors, NuGet audit, no version override), targets (the configs and ban lists by the kind of project, the reference check `PSB0001`–`PSB0003`), the global configs (raised rules and those off with the reason; a test project's on top), `BannedSymbols.txt` (code), `BannedSymbols.Layers.txt` (Domain, Application); `gitleaks/platform.toml` — the secret scanner's text rules, extending a repository's `.gitleaks.toml`. Proven by `GateTests` on `tests/Platform.Shared.Build.Fixtures` (a project per rule, outside the solution: they fail on purpose) |

## Forbidden Patterns
- **AutoMapper** — use explicit static factory methods (`FromEntity()`) instead; no "magic" object-to-object mappers
- **MediatR as event bus** — `INotification` must not be used for domain events; only RabbitMQ via Transactional Outbox
- **Data Annotations for EF mapping** — `[Table]`, `[Required]`, etc. pollute domain; use `IEntityTypeConfiguration<T>` exclusively
- **Custom IUnitOfWork** — `DbContext.SaveChangesAsync()` is the unit of work; no wrapper interfaces
- **Custom RowVersion** — PostgreSQL's `xmin`, which the platform maps on every aggregate root itself (`PlatformMapping`); no `byte[] Version` or `int Version` properties
- **Magic strings** — all functional identifiers (cache keys, error codes, bucket names, folder names) must be type-safe constants/factories
- **A storage vendor's own SDK** — only `AWSSDK.S3` (the S3 API), and only inside `Platform.Shared.Storage`: services see `IObjectStorageClient`
- **Direct `IPublishEndpoint` in command handlers** — events go through `SaveChangesInterceptor` → MassTransit EF Outbox; handler calls `Publish()` only via the interceptor
- **`IQueryable<T>` from repositories** — repositories return `Task<T?>` or `Task<List<T>>`; never leak EF query capabilities to Application layer
- **Business logic in shared libs** — shared libs provide capabilities (Entity base, interceptors, helpers), never domain features (Order, User, etc.)
- **In-memory DB for tests** — use Testcontainers (real PostgreSQL container); no EF Core InMemory or SQLite

## Architectural Rules
- **Time:** the current time comes from the registered `TimeProvider` (`TimeProvider.System` unless a service or a test registers its own first) — never `DateTime.UtcNow`, which the shared checks ban in code; an elapsed wait is a `Stopwatch`
- **The database:** PostgreSQL 17+ (the stack runs 18.3), every database UTF-8 and collated by the built-in `C.UTF-8` provider — `MigrateWithAdvisoryLock` checks it (`PlatformDatabase`) and a service does not start on another; a language's order is a column's own ICU collation, in its migration. Tests: `TestPostgres.Builder()`, `TestImages` (the stack's versions)
- **Settings:** every section a registration reads has a settings class bound with `IOptions`, validated with `Validate(…)` messages that name the key, and `ValidateOnStart` — a missing or invalid value stops the start (the scheduler's section is read as it registers, a job's cron checked by `AddJob`); no silent fallback (`localhost`) in code. A service's `appsettings.json` holds only the product's behaviour; a deployment's environment (addresses, connection strings, secrets, keys) comes from its environment file (`UsePlatformEnvironmentFile`)
- **Clean Architecture:** Domain → Application → Infrastructure → API. Domain depends on nothing except `Platform.Shared.Kernel`
- **DDD Aggregates:** state changes only through explicit methods on Aggregate Root; no public setters; no anemic models
- **CQRS:** MediatR used exclusively for Command/Query dispatch within Application layer; Commands return `Result<T>`, Queries return DTOs
- **Transactional Outbox:** all integration events go through EF Core interceptor → MassTransit Outbox table → background delivery to RabbitMQ; atomic with business data commit
- **Optimistic concurrency:** PostgreSQL's `xmin` as the concurrency token of every aggregate root — mapped by the platform's convention, no configuration repeats it
- **Append-only audit:** `IAuditable` sets `CreatedAtUtc`/`UpdatedAtUtc` via `SaveChangesInterceptor`; `IStatefulEntity` writes state transitions to journal tables
- **ProblemDetails for all errors:** `IExceptionHandler` maps exceptions → RFC 7807 responses; no try/catch in endpoints

## Naming Conventions
- Repository: kebab-case (`platform-libs`)
- .NET Project — a service's layer: `<Product>.<Service>.<Layer>` (PascalCase; the shared checks read the layer from the suffix — `.Domain`, `.Application`, `.Infrastructure`, `.Api`); a single-project process: `<Product>.<Name>.Api`
- Shared library: `Platform.Shared.Kernel` (no product prefix — cross-product)
- NuGet Package: `Platform.Shared.Kernel` (published to GitHub Packages)
- Integration event: `<service-name>.<event-name>` (kebab-case)
- PostgreSQL: `snake_case` for tables, columns, databases, users
- C# code: PascalCase types/methods, camelCase locals/params, `_camelCase` private fields

## Versioning
**Lockstep:** one git tag `vX.Y.Z` → all packages get the same version. The version lives **only** in the tag (CI packs with `-p:Version` from it) and in `CHANGELOG.md` — never in project files. CI publishes on tag push. Every release gets a CHANGELOG entry (and its compare link) in the release commit.

## Commits
Conventional Commits, single line: `type(scope): description`; the scope is the package or area (`kernel`, `web`, `caching`, `messaging`, `infrastructure`, …), `deps` for package bumps, `release` for a version cut. No body, no co-author trailer.

## Build
The libraries build under their own shared checks: the root `Directory.Build.props` / `.targets` import
`src/Platform.Shared.Build/build/*` from the source (and reference its banned-API analyzer), `src/Directory.Build.props`
imports the root's first; `tests/Platform.Shared.Build.Fixtures` stays outside — its projects break the rules on purpose.
```bash
dotnet restore
dotnet build
dotnet test
```

# Changelog

All notable changes to the `Platform.Shared.*` libraries are documented here.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

All packages in this repository are versioned in lockstep (same version number).

## [Unreleased]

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

[Unreleased]: https://github.com/platform-shared/platform-libs/compare/v1.10.0...HEAD
[1.10.0]: https://github.com/platform-shared/platform-libs/compare/v1.9.0...v1.10.0
[1.9.0]: https://github.com/platform-shared/platform-libs/compare/v1.8.0...v1.9.0
[1.8.0]: https://github.com/platform-shared/platform-libs/compare/v1.7.0...v1.8.0
[1.7.0]: https://github.com/platform-shared/platform-libs/compare/v1.6.12...v1.7.0
[1.6.12]: https://github.com/platform-shared/platform-libs/compare/v1.6.11...v1.6.12
[1.6.11]: https://github.com/platform-shared/platform-libs/compare/v1.6.10...v1.6.11
[1.6.10]: https://github.com/platform-shared/platform-libs/compare/v1.6.9...v1.6.10
[1.6.9]: https://github.com/platform-shared/platform-libs/compare/v1.6.0...v1.6.9
[1.3.0]: https://github.com/platform-shared/platform-libs/compare/v1.2.0...v1.3.0
[1.2.0]: https://github.com/platform-shared/platform-libs/compare/v1.1.0...v1.2.0
[1.1.0]: https://github.com/platform-shared/platform-libs/compare/v1.0.0...v1.1.0
[1.0.0]: https://github.com/platform-shared/platform-libs/releases/tag/v1.0.0
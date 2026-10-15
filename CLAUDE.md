# repository-platform-libs — AI Agent Instructions

## Project Type
**.NET 9 Shared Library repository** — publishes NuGet packages to GitHub Packages.

## Purpose
Cross-cutting platform libraries (`Platform.Shared.*`) — reusable capabilities (base classes, interceptors, helpers) for .NET microservices. Provides capabilities, never domain features.

## Technology Stack
- **Runtime:** .NET 10, C# 14
- **Persistence:** EF Core 10, Npgsql (PostgreSQL 16+), xmin concurrency
- **Messaging:** MassTransit 8.3 + RabbitMQ (Transactional Outbox)
- **CQRS:** MediatR 12.4 (commands/queries only, NOT notifications)
- **Storage:** AWSSDK.S3 (S3-compatible API; MinIO in all environments)
- **Validation:** FluentValidation
- **Testing:** NUnit 4, FluentAssertions 7, Testcontainers (PostgreSQL)
- **CI/CD:** GitHub Actions → NuGet push to GitHub Packages (lockstep versioning)

## Libraries & Dependencies
| Library | Depends On | Key Contents |
|---|---|---|
| `Platform.Shared.Kernel` | None | Entity, AggregateRoot, IDomainEvent, Result, Error, IAuditable, ISoftDeletable, IStatefulEntity, DomainException |
| `Platform.Shared.Contracts` | Kernel | IntegrationEvent base, all RabbitMQ integration event records |
| `Platform.Shared.Infrastructure` | Kernel + EF Core + MassTransit + Npgsql | AuditableInterceptor, SoftDeleteInterceptor, StateHistoryInterceptor, DomainEventDispatcherInterceptor, IDomainEventMapper, BaseEntityTypeConfiguration, MigrationExtensions |
| `Platform.Shared.Web` | Kernel + ASP.NET Core | GlobalExceptionHandler (IExceptionHandler), PageResult, HealthChecks, ProblemDetails, OpenAPI, RateLimitingExtensions |
| `Platform.Shared.Security` | Kernel + ASP.NET Core Auth | IUserContext, PlatformAdminRequirement+Handler, JWT helpers |
| `Platform.Shared.Messaging` | Kernel + MassTransit + RabbitMQ | MassTransit RabbitMQ config, ConsumerDefinition base, MessageHeaders |
| `Platform.Shared.Storage` | Kernel + AWSSDK.S3 | IObjectStorageClient, S3ObjectStorageClient, StorageBuckets, StorageFolders |

## Forbidden Patterns
- **AutoMapper** — use explicit static factory methods (`FromEntity()`) instead; no "magic" object-to-object mappers
- **MediatR as event bus** — `INotification` must not be used for domain events; only RabbitMQ via Transactional Outbox
- **Data Annotations for EF mapping** — `[Table]`, `[Required]`, etc. pollute domain; use `IEntityTypeConfiguration<T>` exclusively
- **Custom IUnitOfWork** — `DbContext.SaveChangesAsync()` is the unit of work; no wrapper interfaces
- **Custom RowVersion** — use PostgreSQL `xmin` via `.UseXminAsConcurrencyToken()`; no `byte[] Version` or `int Version` properties
- **Magic strings** — all functional identifiers (cache keys, error codes, bucket names, folder names) must be type-safe constants/factories
- **MinIO-specific SDK** — only `AWSSDK.S3` (S3-compatible API); MinIO is indistinguishable from S3 at the API level
- **Direct `IPublishEndpoint` in command handlers** — events go through `SaveChangesInterceptor` → MassTransit EF Outbox; handler calls `Publish()` only via the interceptor
- **`IQueryable<T>` from repositories** — repositories return `Task<T?>` or `Task<List<T>>`; never leak EF query capabilities to Application layer
- **Business logic in shared libs** — shared libs provide capabilities (Entity base, interceptors, helpers), never domain features (Order, User, etc.)
- **In-memory DB for tests** — use Testcontainers (real PostgreSQL container); no EF Core InMemory or SQLite

## Architectural Rules
- **Clean Architecture:** Domain → Application → Infrastructure → API. Domain depends on nothing except `Platform.Shared.Kernel`
- **DDD Aggregates:** state changes only through explicit methods on Aggregate Root; no public setters; no anemic models
- **CQRS:** MediatR used exclusively for Command/Query dispatch within Application layer; Commands return `Result<T>`, Queries return DTOs
- **Transactional Outbox:** all integration events go through EF Core interceptor → MassTransit Outbox table → background delivery to RabbitMQ; atomic with business data commit
- **Optimistic concurrency:** PostgreSQL `xmin` column as concurrency token on every entity
- **Append-only audit:** `IAuditable` sets `CreatedAtUtc`/`UpdatedAtUtc` via `SaveChangesInterceptor`; `IStatefulEntity` writes state transitions to journal tables
- **ProblemDetails for all errors:** `IExceptionHandler` maps exceptions → RFC 7807 responses; no try/catch in endpoints

## Naming Conventions
- Repository: `repository-<name>` (kebab-case)
- .NET Solution: `<Product>.<Service>Service.sln` (PascalCase with platform prefix)
- .NET Project — Service layer: `<Product>.<Service>Service.Domain` (PascalCase, platform prefix + service + layer)
- .NET Project — BFF: `<Product>.UserBffService` / `<Product>.AdminBffService`
- Shared library: `Platform.Shared.Kernel` (no platform prefix — cross-project)
- NuGet Package: `Platform.Shared.Kernel` (published to GitHub Packages)
- Integration event: `<service-name>.<event-name>` (kebab-case)
- PostgreSQL: `snake_case` for tables, columns, databases, users
- C# code: PascalCase types/methods, camelCase locals/params, `_camelCase` private fields

## Versioning
**Lockstep:** one git tag `vX.Y.Z` → all packages get the same version. CI publishes on tag push.

## Build
```bash
dotnet restore
dotnet build
dotnet test
```

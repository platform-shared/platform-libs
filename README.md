# Platform Shared Libraries

Cross-cutting platform libraries (`Platform.Shared.*`) — reusable building blocks, interceptors, and helpers for .NET microservices. Published as NuGet packages to GitHub Packages with lockstep versioning.

## Libraries

| Package | Description | Dependencies |
|---|---|---|
| `Platform.Shared.Kernel` | DDD building blocks: Entity, AggregateRoot, Result, typed domain errors, DomainEvent, UUIDv7; the platform JSON policy | None |
| `Platform.Shared.Contracts` | The generic integration-event envelope (`IntegrationEvent`) | Kernel |
| `Platform.Shared.Infrastructure` | EF Core interceptors (Audit, Outbox, StateHistory, SoftDelete), base configurations, MediatR behaviors (logging, save-changes, cache invalidation) | Kernel, Contracts, Caching, EF Core, MassTransit, Npgsql |
| `Platform.Shared.Web` | ASP.NET Core helpers: ProblemDetails error contract, Health Checks, Pagination, Rate Limiting, JSON policy wiring, `/version` | Kernel, ASP.NET Core |
| `Platform.Shared.Security` | Auth primitives: local JWT validation, IUserContext, platform.admin handler | Kernel, ASP.NET Core Auth |
| `Platform.Shared.Messaging` | MassTransit/RabbitMQ configuration helpers (EF outbox) | Kernel, MassTransit |
| `Platform.Shared.Storage` | S3-compatible object storage abstraction (MinIO ready) | Kernel, AWSSDK.S3 |
| `Platform.Shared.Caching` | Redis plumbing: typed cache-aside, namespaced keys, after-commit eviction | Kernel, StackExchange.Redis |

## Build

```bash
dotnet build
dotnet test
```

## Publish

Git tag triggers CI to pack and publish all packages to GitHub Packages with the same version.

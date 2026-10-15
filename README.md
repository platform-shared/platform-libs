# Platform Shared Libraries

Cross-cutting platform libraries (`Platform.Shared.*`) — reusable building blocks, interceptors, and helpers for .NET microservices. Published as NuGet packages to GitHub Packages with lockstep versioning.

## Libraries

| Package | Description | Dependencies |
|---|---|---|
| `Platform.Shared.Kernel` | DDD building blocks: Entity, AggregateRoot, ValueObject, Result, DomainEvent | None |
| `Platform.Shared.Contracts` | RabbitMQ integration event contracts | Kernel |
| `Platform.Shared.Infrastructure` | EF Core interceptors (Audit, Outbox, StateHistory), base configurations | Kernel, EF Core, MassTransit, Npgsql |
| `Platform.Shared.Web` | ASP.NET Core helpers: ProblemDetails, Health Checks, Pagination, Rate Limiting | Kernel, ASP.NET Core |
| `Platform.Shared.Security` | Auth primitives: IUserContext, platform.admin handler, JWT config | Kernel, ASP.NET Core Auth |
| `Platform.Shared.Messaging` | MassTransit/RabbitMQ configuration helpers | Kernel, MassTransit |
| `Platform.Shared.Storage` | S3-compatible object storage abstraction (MinIO ready) | Kernel, AWSSDK.S3 |

## Build

```bash
dotnet build
dotnet test
```

## Publish

Git tag triggers CI to pack and publish all packages to GitHub Packages with the same version.

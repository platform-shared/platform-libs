# Changelog

All notable changes to the `Platform.Shared.*` libraries are documented here.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

All packages in this repository are versioned in lockstep (same version number).

## [Unreleased]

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

[Unreleased]: https://github.com/platform-shared/platform-libs/compare/v1.1.0...HEAD
[1.1.0]: https://github.com/platform-shared/platform-libs/compare/v1.0.0...v1.1.0
[1.0.0]: https://github.com/platform-shared/platform-libs/releases/tag/v1.0.0
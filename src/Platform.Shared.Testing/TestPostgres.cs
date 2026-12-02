using Testcontainers.PostgreSql;

namespace Platform.Shared.Testing;

/// <summary>
/// The images of the infrastructure every test runs on: the versions the local stack runs, pinned — so a test never
/// passes on another major version or another C library (sorting, text search) than the platform's.
/// </summary>
public static class TestImages
{
    /// <summary>PostgreSQL, on the same (Debian) base as the local stack's.</summary>
    public const string Postgres = "postgres:18.3";

    /// <summary>Redis — the cache and a BFF's sessions.</summary>
    public const string Redis = "redis:8.6";

    /// <summary>RabbitMQ with its management API (the queue depths some tests read).</summary>
    public const string RabbitMq = "rabbitmq:4.3-management";

    /// <summary>Garage, the S3-compatible object storage (one node).</summary>
    public const string Garage = "dxflrs/garage:v2.5.0";
}

/// <summary>
/// The one PostgreSQL every test runs on (<see cref="TestImages.Postgres"/>), its databases created as the platform's
/// are everywhere — UTF-8, collated by the built-in C.UTF-8 provider (the service checks it at start).
/// </summary>
public static class TestPostgres
{
    /// <summary>
    /// The arguments of the cluster's creation, said explicitly rather than left to the image's locale (a libc one,
    /// whose order changes with the C library); the local stack and production create theirs the same way.
    /// </summary>
    public const string InitDbArguments = "--encoding=UTF8 --locale-provider=builtin --builtin-locale=C.UTF-8 --locale=C.UTF-8";

    /// <summary>A container builder on the platform's image, its cluster created as the platform's; the test names its database and user.</summary>
    public static PostgreSqlBuilder Builder() =>
        new PostgreSqlBuilder(TestImages.Postgres).WithEnvironment("POSTGRES_INITDB_ARGS", InitDbArguments);
}

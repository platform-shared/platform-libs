using System.Text;
using NUnit.Framework;
using Platform.Shared.Testing;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;
using Testcontainers.Redis;

// The fixtures share one PostgreSQL, one Redis and one RabbitMQ: they run one at a time, whatever a fixture may declare.
[assembly: LevelOfParallelism(1)]

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// Starts one real PostgreSQL, one real Redis and one real RabbitMQ container for the whole
/// assembly and creates the test schema once. Interceptor tests build their own
/// DbContext (with the specific interceptor under test) against the shared Postgres
/// connection; caching tests use the shared Redis connection; messaging tests build their
/// own bus host against the shared broker. Unique ids/keys per test.
/// </summary>
[SetUpFixture]
public sealed class IntegrationTestFixture
{
    public const string BrokerUser = "platform";
    public const string BrokerPassword = "platform";
    private const int BrokerManagementPort = 15672;
    private const string BrokerPlugins = "[rabbitmq_management,rabbitmq_shovel,rabbitmq_shovel_management].\n";

    private static PostgreSqlContainer _postgres = null!;
    private static RedisContainer _redis = null!;
    private static RabbitMqContainer _rabbitMq = null!;

    public static string ConnectionString { get; private set; } = null!;

    public static string RedisConnectionString { get; private set; } = null!;

    public static string RabbitMqConnectionString { get; private set; } = null!;

    /// <summary>The broker's management API (queue depths), authenticated with <see cref="BrokerUser"/>.</summary>
    public static Uri RabbitMqManagementUri { get; private set; } = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _postgres = TestPostgres.Builder().Build();
        _redis = new RedisBuilder(TestImages.Redis).Build();
        _rabbitMq = new RabbitMqBuilder(TestImages.RabbitMq)
            .WithUsername(BrokerUser)
            .WithPassword(BrokerPassword)
            .WithPortBinding(BrokerManagementPort, true)
            // The shovel's plugins beside the management's: an operator moves a failed message back from its _error
            // queue with them (the management UI's "Move messages"), and a test does the same.
            .WithResourceMapping(Encoding.ASCII.GetBytes(BrokerPlugins), "/etc/rabbitmq/enabled_plugins")
            .Build();
        await Task.WhenAll(_postgres.StartAsync(), _redis.StartAsync(), _rabbitMq.StartAsync());
        ConnectionString = _postgres.GetConnectionString();
        RedisConnectionString = _redis.GetConnectionString();
        RabbitMqConnectionString = _rabbitMq.GetConnectionString();
        RabbitMqManagementUri = new Uri($"http://{_rabbitMq.Hostname}:{_rabbitMq.GetMappedPublicPort(BrokerManagementPort)}");

        await using var ctx = TestDb.Create(ConnectionString);
        await ctx.Database.EnsureCreatedAsync();
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        if (_postgres is not null)
        {
            await _postgres.DisposeAsync();
        }

        if (_redis is not null)
        {
            await _redis.DisposeAsync();
        }

        if (_rabbitMq is not null)
        {
            await _rabbitMq.DisposeAsync();
        }
    }
}

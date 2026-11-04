using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Platform.Shared.Infrastructure.Housekeeping;

/// <summary>
/// The one housekeeping job of a service. At start, and then every period, a pass runs the registered
/// <see cref="IHousekeepingTask"/>s one after another, in the order they were added, each in a scope of its own; a
/// failing task is logged with its exception and the next one still runs. One pass at a time across the service's
/// instances: a pass first takes a PostgreSQL advisory lock on the service's database, and an instance that finds it
/// taken skips its pass. Every pass and every task logs its start, its end and its duration.
/// </summary>
public sealed class HousekeepingService : BackgroundService
{
    /// <summary>The key of the advisory lock a pass holds (a hash of it, as <c>hashtextextended</c> gives it).</summary>
    public const string LockKey = "platform:housekeeping";

    private readonly IServiceScopeFactory _scopes;
    private readonly HousekeepingSettings _settings;
    private readonly ILogger<HousekeepingService> _logger;

    internal HousekeepingService(
        IServiceScopeFactory scopes, HousekeepingSettings settings, ILogger<HousekeepingService> logger)
    {
        _scopes = scopes;
        _settings = settings;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // A pass at start too: a service restarted more often than the period would otherwise never run one.
        using var timer = new PeriodicTimer(_settings.Period);
        do
        {
            try
            {
                await RunPassAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                // The lock could not be taken (the database away for a moment); the service goes on, the next pass retries.
                _logger.LogWarning(ex, "Housekeeping pass could not start; the next pass retries");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>
    /// Runs one pass now. Returns false when it was skipped because another instance is running one. A failing task does
    /// not fail the pass; failing to take the lock (the database unreachable) does.
    /// </summary>
    public async Task<bool> RunPassAsync(CancellationToken cancellationToken = default)
    {
        await using var lockSession = await TryLockAsync(cancellationToken);
        if (lockSession is null)
        {
            _logger.LogInformation("Housekeeping pass skipped: another instance is running one");
            return false;
        }

        _logger.LogInformation("Housekeeping pass started with {TaskCount} task(s)", _settings.Tasks.Count);
        var stopwatch = Stopwatch.StartNew();
        var failed = 0;
        foreach (var taskType in _settings.Tasks)
        {
            if (!await RunTaskAsync(taskType, cancellationToken))
            {
                failed++;
            }
        }

        stopwatch.Stop();
        _logger.Log(
            failed == 0 ? LogLevel.Information : LogLevel.Warning,
            "Housekeeping pass finished in {ElapsedMs}ms: {Succeeded} task(s) succeeded, {Failed} failed",
            stopwatch.ElapsedMilliseconds,
            _settings.Tasks.Count - failed,
            failed);
        return true;
    }

    private async Task<bool> RunTaskAsync(Type taskType, CancellationToken cancellationToken)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var name = taskType.Name;
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var task = (IHousekeepingTask)scope.ServiceProvider.GetRequiredService(taskType);
            name = task.Name;

            // The task's own lines carry its name too.
            using (_logger.BeginScope(new Dictionary<string, object> { ["HousekeepingTask"] = name }))
            {
                _logger.LogInformation("Housekeeping task {HousekeepingTask} started", name);
                await task.RunAsync(cancellationToken);
            }

            stopwatch.Stop();
            _logger.LogInformation(
                "Housekeeping task {HousekeepingTask} finished in {ElapsedMs}ms", name, stopwatch.ElapsedMilliseconds);
            return true;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            stopwatch.Stop();
            _logger.LogError(
                ex,
                "Housekeeping task {HousekeepingTask} failed after {ElapsedMs}ms; the next pass runs it again",
                name,
                stopwatch.ElapsedMilliseconds);
            return false;
        }
    }

    /// <summary>
    /// Takes the pass lock on a connection of its own, outside the pool: the lock belongs to that session, so closing the
    /// connection — or the process dying — releases it, and no pooled connection goes back to the pool still holding it.
    /// Null when another session holds it. An advisory lock is a PostgreSQL function EF Core has no form for.
    /// </summary>
    private async Task<NpgsqlConnection?> TryLockAsync(CancellationToken cancellationToken)
    {
        string connectionString;
        await using (var scope = _scopes.CreateAsyncScope())
        {
            connectionString = _settings.ConnectionString(scope.ServiceProvider);
        }

        var connection = new NpgsqlConnection(
            new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
            await using var command = new NpgsqlCommand("SELECT pg_try_advisory_lock(hashtextextended(@key, 0))", connection);
            command.Parameters.AddWithValue("key", LockKey);
            if (await command.ExecuteScalarAsync(cancellationToken) is true)
            {
                return connection;
            }
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }

        await connection.DisposeAsync();
        return null;
    }
}

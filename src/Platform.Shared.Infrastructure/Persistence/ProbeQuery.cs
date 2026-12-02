using Npgsql;

namespace Platform.Shared.Infrastructure.Persistence;

/// <summary>
/// A query a readiness check runs against the service's database.
/// <list type="bullet">
/// <item>Its own connection, outside the pool and outside any DbContext: a probe stuck on a server that stopped
/// answering must not leave a hung connection in the pool the service uses, nor block disposing a DbContext.</item>
/// <item>Cancellation ends it at once (no wait for the server to acknowledge a cancel request), and the wait is
/// also bounded on our side — so the platform's per-check timeout really bounds the probe.</item>
/// </list>
/// </summary>
public static class ProbeQuery
{
    /// <summary>
    /// Runs <paramref name="sql"/> and returns the first column of its first row — null when it returns no row,
    /// <see cref="DBNull"/> for a SQL null.
    /// </summary>
    public static Task<object?> ScalarAsync(string connectionString, string sql, CancellationToken cancellationToken)
        => RunAsync(connectionString, sql, cancellationToken).WaitAsync(cancellationToken);

    private static async Task<object?> RunAsync(string connectionString, string sql, CancellationToken cancellationToken)
    {
        var probe = new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false, CancellationTimeout = -1 };
        await using var connection = new NpgsqlConnection(probe.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync(cancellationToken);
    }
}

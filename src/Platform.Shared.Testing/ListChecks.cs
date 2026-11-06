using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using NUnit.Framework;
using Platform.Shared.Kernel.Paging;

namespace Platform.Shared.Testing;

/// <summary>
/// The shared checks of a list a service's list test runs on a real PostgreSQL: that each filter and sort of its
/// whitelist can be served by an index, and that walking a feed by cursor reads every row once. What they cannot
/// prove — selectivity and cost at production volume — is monitoring's job.
/// </summary>
public static class ListChecks
{
    /// <summary>
    /// The query can be served by an index: with sequential scans switched off for this probe (on a tiny test table
    /// the planner would always scan), <c>EXPLAIN</c> of its SQL names no <c>Seq Scan</c> on <paramref name="table"/>.
    /// Raw SQL because EF Core has no form for <c>EXPLAIN</c>; the query itself is the one the service runs.
    /// With <paramref name="index"/> the plan must also read that index (<see cref="PlanUsesIndex"/>): "no
    /// <c>Seq Scan</c>" alone passes another index than the one the list is meant for — the full one where a partial
    /// index should serve. Which of several indexes the planner picks depends on the table's statistics: on a table
    /// of a few rows any index is cheapest, so a test that names the index gives the table a realistic volume first,
    /// vacuumed and analyzed as autovacuum keeps a live one (a GIN index holds new rows in a pending list until a
    /// vacuum, and its cost looks high meanwhile). Returns the plan.
    /// </summary>
    public static async Task<string> AssertIndexedAsync<T>(DbContext db, IQueryable<T> query, string table, string? index = null)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("SET LOCAL enable_seqscan = off");
        await using var command = query.CreateDbCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = "EXPLAIN " + command.CommandText;

        var lines = new List<string>();
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                lines.Add(reader.GetString(0));
            }
        }

        var plan = string.Join(Environment.NewLine, lines);
        Assert.That(plan, Does.Not.Contain($"Seq Scan on {table}"), $"No index serves this query:{Environment.NewLine}{plan}");
        if (index is not null)
        {
            Assert.That(PlanUsesIndex(plan, index), Is.True, $"The query is not served by {index}:{Environment.NewLine}{plan}");
        }

        return plan;
    }

    /// <summary>
    /// Whether an <c>EXPLAIN</c> plan reads the index named <paramref name="index"/>: an index or index-only scan using
    /// it — forward or backward (a descending order reads an ascending index backward) — or a bitmap index scan on it
    /// (the name whole — <c>ix_a</c> is not <c>ix_a_b</c>).
    /// </summary>
    public static bool PlanUsesIndex(string plan, string index)
        => Regex.IsMatch(plan,
            $@"(Index Scan(?: Backward)? using|Index Only Scan(?: Backward)? using|Bitmap Index Scan on) {Regex.Escape(index)}\b");

    /// <summary>
    /// Walks a feed from its first page to its last, calling <paramref name="betweenPages"/> after each page (to
    /// write meanwhile), and returns every item read; fails on an item read twice. The caller checks the order and
    /// that every row that existed before the walk was read.
    /// </summary>
    public static async Task<IReadOnlyList<T>> WalkAsync<T>(
        Func<string?, Task<CursorPage<T>>> readPage, Func<T, Guid> id, Func<Task>? betweenPages = null)
    {
        var items = new List<T>();
        string? cursor = null;
        do
        {
            var page = await readPage(cursor);
            items.AddRange(page.Items);
            cursor = page.NextCursor;
            if (betweenPages is not null)
            {
                await betweenPages();
            }
        }
        while (cursor is not null);

        Assert.That(items.Select(id), Is.Unique, "A feed read a row twice.");
        return items;
    }
}

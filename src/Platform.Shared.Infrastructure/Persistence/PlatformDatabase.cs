using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Platform.Shared.Infrastructure.Persistence;

/// <summary>
/// The database a service runs on is the platform's: UTF-8, and collated by PostgreSQL's built-in provider (C.UTF-8,
/// PostgreSQL 17 and later) — strings ordered by code point, the same on every server and after every OS upgrade (a
/// libc collation changes with the C library, and the indexes built on it silently go wrong), with Unicode upper and
/// lower case. A column that needs a language's order says so itself, with an ICU collation in its migration. Whoever
/// creates the database — the test container, the local stack, production — creates it so; a service checks it before
/// its migrations and does not start on another one.
/// </summary>
public static class PlatformDatabase
{
    /// <summary>The database's encoding, as PostgreSQL names it.</summary>
    public const string Encoding = "UTF8";

    /// <summary>The collation provider: PostgreSQL's own, independent of the C library.</summary>
    public const string LocaleProvider = "builtin";

    /// <summary>The collation: code-point order, Unicode case.</summary>
    public const string Locale = "C.UTF-8";

    /// <summary>The oldest PostgreSQL with the built-in provider (<c>server_version_num</c>).</summary>
    public const int MinimumServerVersion = 170000;

    /// <summary>How to create such a database, for the error that refuses another one.</summary>
    public const string HowToCreate =
        "initdb --encoding=UTF8 --locale-provider=builtin --builtin-locale=C.UTF-8 " +
        "(or CREATE DATABASE … ENCODING 'UTF8' LOCALE_PROVIDER builtin BUILTIN_LOCALE 'C.UTF-8' TEMPLATE template0)";

    /// <summary>
    /// Refuses a database that is not the platform's, naming what differs. Catalog queries — EF Core has no form for
    /// them.
    /// </summary>
    public static void EnsurePlatformDatabase(this DatabaseFacade database)
    {
        var connection = database.GetDbConnection();
        var opened = connection.State != ConnectionState.Open;
        if (opened)
        {
            connection.Open();
        }

        try
        {
            using (var version = connection.CreateCommand())
            {
                version.CommandText = "SELECT current_setting('server_version_num')::int";
                var number = Convert.ToInt32(version.ExecuteScalar(), CultureInfo.InvariantCulture);
                if (number < MinimumServerVersion)
                {
                    throw new InvalidOperationException(
                        $"PostgreSQL {number / 10000} is too old for the platform: 17 or later is required (the built-in collation provider).");
                }
            }

            using var settings = connection.CreateCommand();
            settings.CommandText =
                "SELECT current_database(), pg_encoding_to_char(encoding), datlocprovider::text, coalesce(datlocale, '') " +
                "FROM pg_database WHERE datname = current_database()";
            using var reader = settings.ExecuteReader();
            reader.Read();
            var name = reader.GetString(0);
            var encoding = reader.GetString(1);
            var provider = reader.GetString(2) switch
            {
                "b" => "builtin",
                "c" => "libc",
                "i" => "icu",
                var other => other
            };
            var locale = reader.GetString(3);

            var problems = new List<string>();
            if (encoding != Encoding)
            {
                problems.Add($"its encoding is {encoding}, not {Encoding}");
            }

            if (provider != LocaleProvider || locale != Locale)
            {
                problems.Add($"its collation is {provider} '{locale}', not {LocaleProvider} '{Locale}'");
            }

            if (problems.Count > 0)
            {
                throw new InvalidOperationException(
                    $"The database '{name}' is not the platform's: {string.Join("; ", problems)}. Create it with {HowToCreate}.");
            }
        }
        finally
        {
            if (opened)
            {
                connection.Close();
            }
        }
    }
}

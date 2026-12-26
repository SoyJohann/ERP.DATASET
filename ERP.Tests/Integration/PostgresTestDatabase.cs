using ERP.DATA.Repositories;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ERP.Tests.Integration;

/// <summary>
/// Base de datos PostgreSQL dedicada a las pruebas de integración.
///
/// Se usa una base separada (<c>ERP_DB_TEST</c>) para poder ejecutar servicios
/// reales (transacciones, SQL atómico, <c>FOR UPDATE</c>, RowVersion) sin tocar
/// la base de desarrollo. Antes de cada prueba se vacían las tablas.
///
/// Se puede sobreescribir la conexión con la variable de entorno
/// <c>ERP_TEST_CONNECTION</c>.
/// </summary>
public static class PostgresTestDatabase
{
    private const string DefaultConnection =
        "Host=localhost;Database=ERP_DB_TEST;Username=postgres;Password=1234;Port=5432;Include Error Detail=true;Command Timeout=30";

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static bool _databaseReady;

    public static string ConnectionString =>
        Environment.GetEnvironmentVariable("ERP_TEST_CONNECTION") ?? DefaultConnection;

    public static string TestDatabaseName =>
        new NpgsqlConnectionStringBuilder(ConnectionString).Database
        ?? throw new InvalidOperationException("La cadena de pruebas no incluye Database.");

    public static MainDataContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<MainDataContext>()
            .UseNpgsql(ConnectionString)
            .Options;

        return new MainDataContext(options);
    }

    public static IDbContextFactory<MainDataContext> CreateContextFactory()
        => new TestContextFactory();

    private sealed class TestContextFactory : IDbContextFactory<MainDataContext>
    {
        public MainDataContext CreateDbContext() => CreateContext();

        public Task<MainDataContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(CreateContext());
    }

    /// <summary>
    /// Deja la base de pruebas vacía (conservando el esquema y el historial de migraciones).
    /// </summary>
    public static async Task ResetAsync()
    {
        await Gate.WaitAsync();
        try
        {
            await EnsureDatabaseAsync();

            await using var context = CreateContext();
            await context.Database.MigrateAsync();

            var tables = await context.Database
                .SqlQueryRaw<string>(
                    "SELECT tablename AS \"Value\" FROM pg_tables " +
                    "WHERE schemaname = 'public' AND tablename <> '__EFMigrationsHistory'")
                .ToListAsync();

            if (tables.Count == 0)
                return;

            var quoted = string.Join(", ", tables.Select(t => $"\"{t.Replace("\"", "\"\"")}\""));
            await context.Database.ExecuteSqlRawAsync($"TRUNCATE TABLE {quoted} RESTART IDENTITY CASCADE;");
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task EnsureDatabaseAsync()
    {
        if (_databaseReady)
            return;

        var builder = new NpgsqlConnectionStringBuilder(ConnectionString);
        var database = builder.Database;
        builder.Database = "postgres";

        await using var connection = new NpgsqlConnection(builder.ConnectionString);
        await connection.OpenAsync();

        await using (var exists = new NpgsqlCommand(
            "SELECT 1 FROM pg_database WHERE datname = @name", connection))
        {
            exists.Parameters.AddWithValue("name", database!);
            var result = await exists.ExecuteScalarAsync();
            if (result is not null)
            {
                _databaseReady = true;
                return;
            }
        }

        await using var create = new NpgsqlCommand($"CREATE DATABASE \"{database!.Replace("\"", "\"\"")}\"", connection);
        await create.ExecuteNonQueryAsync();

        _databaseReady = true;
    }
}

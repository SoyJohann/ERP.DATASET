using Xunit;

namespace ERP.Tests.Integration;

/// <summary>
/// Inicializa una base PostgreSQL limpia con datos base antes de cada prueba.
/// </summary>
public abstract class IntegrationTestBase : IAsyncLifetime
{
    protected SeedIds Ids { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await PostgresTestDatabase.ResetAsync();
        Ids = await TestDataSeeder.SeedAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;
}

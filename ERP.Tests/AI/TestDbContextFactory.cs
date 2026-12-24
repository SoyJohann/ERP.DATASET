using ERP.DATA.Repositories;
using Microsoft.EntityFrameworkCore;

namespace ERP.Tests.AI;

/// <summary>
/// Factoría de contextos EF Core InMemory para probar herramientas y servicios
/// de IA sin PostgreSQL ni datos reales.
/// </summary>
internal sealed class TestDbContextFactory(DbContextOptions<MainDataContext> options)
    : IDbContextFactory<MainDataContext>
{
    public static TestDbContextFactory InMemory(string baseDatos) =>
        new(new DbContextOptionsBuilder<MainDataContext>()
            .UseInMemoryDatabase(baseDatos)
            .Options);

    public MainDataContext CreateDbContext() => new(options);
}

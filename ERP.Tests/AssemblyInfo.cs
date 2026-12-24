using Xunit;

// Las pruebas de integración comparten la base PostgreSQL ERP_DB_TEST y la
// vacían antes de cada caso; por eso no deben ejecutarse en paralelo.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

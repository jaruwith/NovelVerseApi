using Xunit;

// PostgreSQL/Testcontainers fixtures share a development WebApplicationFactory
// and database lifecycle. Serializing collections prevents concurrent fixture
// startup/disposal from orphaning testhost processes or exhausting Docker/DB
// resources. Test methods within a collection remain async and deterministic.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

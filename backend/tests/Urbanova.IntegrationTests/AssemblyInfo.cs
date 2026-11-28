using Xunit;

// Integration tests only use the dedicated LocalDB scratch databases (Urbanova_Test,
// Urbanova_Test_Companies, Urbanova_Test_RateLimit, Urbanova_Test_Isolation,
// Urbanova_Test_Exclusive, Urbanova_Test_Migration) — never Urbanova_Dev or production.
// Never run in parallel.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

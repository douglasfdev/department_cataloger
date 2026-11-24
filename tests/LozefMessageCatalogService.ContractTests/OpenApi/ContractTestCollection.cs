using Xunit;

namespace LozefMessageCatalogService.ContractTests.OpenApi;

/// <summary>
/// Collection definition to share a single TestWebApplicationFactory across all contract tests.
/// This ensures AppConfig is only initialized once.
/// </summary>
[CollectionDefinition("ContractTests")]
public class ContractTestCollection : ICollectionFixture<TestWebApplicationFactory>
{
}
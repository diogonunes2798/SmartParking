using Parking.IntegrationTests.Api;

namespace Parking.IntegrationTests.Api.Reports;

/// <summary><see cref="ReportEndpointsScenarios"/> in variant V-PG.</summary>
public sealed class ReportEndpointsVpgTests(VpgApiFactory factory) : ReportEndpointsScenarios(factory), IClassFixture<VpgApiFactory>;

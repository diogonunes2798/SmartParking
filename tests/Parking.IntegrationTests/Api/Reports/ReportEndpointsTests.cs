using Parking.IntegrationTests.Api;

namespace Parking.IntegrationTests.Api.Reports;

/// <summary><see cref="ReportEndpointsScenarios"/> in variant H.</summary>
public sealed class ReportEndpointsTests(ApiFactory factory) : ReportEndpointsScenarios(factory), IClassFixture<ApiFactory>;

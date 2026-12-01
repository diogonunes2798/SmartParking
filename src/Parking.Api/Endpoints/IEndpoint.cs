namespace Parking.Api.Endpoints;

/// <summary>One HTTP feature. Implementations are discovered and mapped under <c>/api/v1</c>.</summary>
internal interface IEndpoint
{
    void Map(IEndpointRouteBuilder endpoints);
}

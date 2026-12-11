namespace Parking.IntegrationTests.Fixtures;

/// <summary>The authenticated MongoDB of <see cref="AuthMongoFixture"/> with the role of variant V-MG.</summary>
public sealed class AuthVmgMongoFixture : AuthMongoFixture
{
    protected override string RolesScript => "parking-roles-vmg.js";
}

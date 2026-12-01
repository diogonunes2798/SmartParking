namespace Parking.Domain.Users;

/// <summary>A user. Personal data, encrypted, arrives in F4 (decision F2-USR).</summary>
public sealed class User
{
    private User()
    {
    }

    public Guid Id { get; private set; }

    public static User Create() => new() { Id = Guid.CreateVersion7() };
}

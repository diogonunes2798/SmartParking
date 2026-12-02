namespace Parking.Domain.Users;

/// <summary>
/// A user (spec section 5). Name and e-mail are held only encrypted, by whoever builds the user
/// (F4-SEC); erasure removes them and leaves the identifier, which pseudonymises the person's
/// sessions and payments.
/// </summary>
public sealed class User
{
    private User()
    {
    }

    public Guid Id { get; private set; }

    public string? EncryptedName { get; private set; }

    public string? EncryptedEmail { get; private set; }

    public static User Create() => new() { Id = Guid.CreateVersion7() };

    public static User Register(string encryptedName, string encryptedEmail)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(encryptedName);
        ArgumentException.ThrowIfNullOrWhiteSpace(encryptedEmail);

        return new User { Id = Guid.CreateVersion7(), EncryptedName = encryptedName, EncryptedEmail = encryptedEmail };
    }

    public void ErasePersonalData() => (EncryptedName, EncryptedEmail) = (null, null);
}

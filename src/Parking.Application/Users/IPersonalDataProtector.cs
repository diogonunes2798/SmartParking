namespace Parking.Application.Users;

/// <summary>Application-level encryption of personal data (Q7, F4-SEC); the same in every variant.</summary>
public interface IPersonalDataProtector
{
    string Protect(string value);

    string Unprotect(string protectedValue);
}

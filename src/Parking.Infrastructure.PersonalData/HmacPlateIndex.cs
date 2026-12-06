using System.Security.Cryptography;
using System.Text;
using Parking.Application.Users;

namespace Parking.Infrastructure.PersonalData;

/// <summary>HMAC-SHA256 of the normalised plate with a key kept outside the database and the repository (Q16).</summary>
internal sealed class HmacPlateIndex(byte[] key) : IPlateIndex
{
    public string Compute(string normalisedPlate) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(normalisedPlate)));
}

namespace SecureLearn.Application.Features.Uploads;

/// <summary>Server-made storage keys: <c>{offeringId}/{Guid v7, N format}</c>, no extension, nothing from the client.</summary>
public static class StorageKeys
{
    public static string ForOffering(Guid offeringId) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{offeringId:D}/{Guid.CreateVersion7():N}");
}

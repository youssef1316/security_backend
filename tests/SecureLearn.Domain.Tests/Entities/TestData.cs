namespace SecureLearn.Domain.Tests.Entities;

internal static class TestData
{
    public static readonly DateTimeOffset Now = new(2026, 1, 15, 10, 0, 0, TimeSpan.Zero);
    public static readonly string Sha = new('a', 64);

    public static Guid Id() => Guid.CreateVersion7();
}

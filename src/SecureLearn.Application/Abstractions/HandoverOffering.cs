namespace SecureLearn.Application.Abstractions;

/// <summary>One offering that a new Course Director takes over (D103): its id and who directs it now.</summary>
public sealed record HandoverOffering(Guid OfferingId, Guid CurrentDirectorId);

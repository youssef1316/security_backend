namespace SecureLearn.Application.Features.Materials;

/// <summary>Body of <c>PATCH /api/offerings/{offeringId}/materials/{materialId}/visibility</c>: <c>true</c> hides the material from students.</summary>
public sealed record SetMaterialVisibilityRequest(bool? Hidden);

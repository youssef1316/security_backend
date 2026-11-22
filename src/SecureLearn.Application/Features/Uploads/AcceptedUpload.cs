using SecureLearn.Application.Abstractions;

namespace SecureLearn.Application.Features.Uploads;

/// <summary>A staged file that passed every check. The caller commits it (<see cref="UploadIntake.CommitAsync"/>) or discards it.</summary>
public sealed record AcceptedUpload(StagedFile Staged, SanitizedFileName Name, AllowedFileType Type);

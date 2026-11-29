namespace SecureLearn.Application.Abstractions;

/// <summary>The few facts about a (not deleted) course the Course Director use cases need. <see cref="DepartmentId"/> decides which directors may add offerings (D104).</summary>
public sealed record CourseRef(Guid Id, Guid DepartmentId, string Code, string Title);

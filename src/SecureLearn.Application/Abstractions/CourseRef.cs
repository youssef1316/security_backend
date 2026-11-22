namespace SecureLearn.Application.Abstractions;

/// <summary>The few facts about a (not deleted) course the Course Director use cases need. <see cref="CreatedBy"/> is the director who owns it.</summary>
public sealed record CourseRef(Guid Id, Guid CreatedBy, string Code, string Title);

namespace SecureLearn.Application.Features.Enrolments;

/// <summary>Body of <c>POST /api/students-admin/offerings/{offeringId}/enrolments</c>. Only the student: the offering comes from the route, the enroller from the session.</summary>
public sealed record EnrolStudentRequest(Guid? StudentId);

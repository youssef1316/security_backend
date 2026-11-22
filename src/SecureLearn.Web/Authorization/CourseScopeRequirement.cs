using Microsoft.AspNetCore.Authorization;
using SecureLearn.Application.Abstractions;

namespace SecureLearn.Web.Authorization;

/// <summary>"The caller may do <see cref="Action"/> on the offering named in the route." Checked by <see cref="CourseScopeHandler"/>.</summary>
public sealed record CourseScopeRequirement(CourseAction Action) : IAuthorizationRequirement;

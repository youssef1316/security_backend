using SecureLearn.Domain.Constants;

namespace SecureLearn.Application.Features.Staff;

/// <summary>
/// The only roles a Course Director may hand out (guide section 11: "TA or Lecturer, rejects any other role"). The same
/// names are the global marker the person must already hold (set by the System Admin at account creation).
/// </summary>
public static class StaffRoles
{
    public static readonly IReadOnlySet<string> Assignable =
        new HashSet<string>(StringComparer.Ordinal) { RoleNames.TA, RoleNames.Lecturer };
}

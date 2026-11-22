using FluentValidation;

namespace SecureLearn.Application.Features.Enrolments;

internal sealed class EnrolStudentRequestValidator : AbstractValidator<EnrolStudentRequest>
{
    public EnrolStudentRequestValidator() =>
        RuleFor(x => x.StudentId).NotNull().NotEqual(Guid.Empty);
}

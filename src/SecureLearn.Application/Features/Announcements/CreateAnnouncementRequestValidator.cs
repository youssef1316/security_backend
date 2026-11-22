using FluentValidation;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Features.Announcements;

internal sealed class CreateAnnouncementRequestValidator : AbstractValidator<CreateAnnouncementRequest>
{
    public CreateAnnouncementRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(Announcement.TitleMaxLength)
            .Must(t => t is null || !t.Any(char.IsControl)).WithMessage("'Title' must not contain control characters.");
        RuleFor(x => x.Body).NotEmpty().MaximumLength(Announcement.BodyMaxLength)
            .Must(v => v is null || v.All(c => !char.IsControl(c) || c is '\n' or '\r' or '\t'))
            .WithMessage("'Body' must not contain control characters.");
    }
}

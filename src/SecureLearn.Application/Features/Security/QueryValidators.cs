using FluentValidation;
using SecureLearn.Application.Abstractions;

namespace SecureLearn.Application.Features.Security;

internal sealed class IncidentsQueryValidator : AbstractValidator<IncidentsQuery>
{
    public IncidentsQueryValidator(IClock clock)
    {
        RuleFor(x => x).Custom((query, context) => ReportFilters.CheckWindow(context, query.From, query.To, clock.UtcNow));
        RuleFor(x => x.Type).Must(type => string.IsNullOrWhiteSpace(type) || IncidentTypes.All.Contains(type.Trim(), StringComparer.Ordinal))
            .WithMessage("'Type' must be one of: " + string.Join(", ", IncidentTypes.All) + ".");
        RuleFor(x => x.Ip).Ip();
        RuleFor(x => x.Page).PageNumber();
        RuleFor(x => x.PageSize).PageSize();
        // The incidents of several tables are merged in memory, so the page position is bounded.
        RuleFor(x => x).Must(x => (long)x.Page * x.PageSize <= SecurityReportRules.MaxIncidentDepth)
            .WithName("Page").WithMessage($"'Page' times 'PageSize' may not be more than {SecurityReportRules.MaxIncidentDepth}. Narrow the time window instead.");
    }
}

internal sealed class LoginAttemptsQueryValidator : AbstractValidator<LoginAttemptsQuery>
{
    public LoginAttemptsQueryValidator(IClock clock)
    {
        RuleFor(x => x).Custom((query, context) => ReportFilters.CheckWindow(context, query.From, query.To, clock.UtcNow));
        RuleFor(x => x.Email).Text(ReportFilters.EmailMaxLength);
        RuleFor(x => x.Ip).Ip();
        RuleFor(x => x.Outcome).Must(value => string.IsNullOrWhiteSpace(value) || LoginOutcomes.All.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase))
            .WithMessage("'Outcome' must be 'success' or 'failure'.");
        RuleFor(x => x.Page).PageNumber();
        RuleFor(x => x.PageSize).PageSize();
    }
}

internal sealed class AuditLogsQueryValidator : AbstractValidator<AuditLogsQuery>
{
    public AuditLogsQueryValidator(IClock clock)
    {
        RuleFor(x => x).Custom((query, context) => ReportFilters.CheckWindow(context, query.From, query.To, clock.UtcNow));
        RuleFor(x => x.Action).Token();
        RuleFor(x => x.EntityType).Token();
        RuleFor(x => x.Ip).Ip();
        RuleFor(x => x.Page).PageNumber();
        RuleFor(x => x.PageSize).PageSize();
    }
}

internal sealed class AccessReportQueryValidator : AbstractValidator<AccessReportQuery>
{
    public AccessReportQueryValidator(IClock clock)
    {
        RuleFor(x => x).Custom((query, context) => ReportFilters.CheckWindow(context, query.From, query.To, clock.UtcNow));
        RuleFor(x => x.Page).PageNumber();
        RuleFor(x => x.PageSize).PageSize();
    }
}

internal sealed class AccessExportQueryValidator : AbstractValidator<AccessExportQuery>
{
    public AccessExportQueryValidator(IClock clock) =>
        RuleFor(x => x).Custom((query, context) => ReportFilters.CheckWindow(context, query.From, query.To, clock.UtcNow));
}

/// <summary>The values of the login-attempts <c>outcome</c> filter.</summary>
public static class LoginOutcomes
{
    public const string Success = "success";
    public const string Failure = "failure";

    public static readonly IReadOnlyList<string> All = [Success, Failure];
}

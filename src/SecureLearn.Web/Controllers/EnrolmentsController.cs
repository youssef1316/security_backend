using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecureLearn.Application.Features.Enrolments;
using SecureLearn.Web.Authorization;
using SecureLearn.Web.Extensions;

namespace SecureLearn.Web.Controllers;

/// <summary>
/// Students Admin: list / create the enrolments of an offering and change an enrolment's status. Role policy
/// <c>StudentsAdmin</c> only (the Students Admin has no course action, D36); the offering in the route is checked to exist (404).
/// </summary>
[ApiController]
[Route("api/students-admin")]
[Authorize(Policy = Policies.StudentsAdmin)]
public sealed class EnrolmentsController(EnrolmentService enrolments) : ControllerBase
{
    [HttpGet("offerings/{offeringId:guid}/enrolments")]
    public async Task<IActionResult> List(Guid offeringId, [FromQuery] ListEnrolmentsQuery query, CancellationToken cancellationToken) =>
        (await enrolments.ListEnrolmentsAsync(offeringId, query, cancellationToken)).ToActionResult(this);

    /// <summary>Enrols a student. 201; 409 when the student is already enrolled or is staff on this offering (D44).</summary>
    [HttpPost("offerings/{offeringId:guid}/enrolments")]
    public async Task<IActionResult> Enrol(Guid offeringId, EnrolStudentRequest request, CancellationToken cancellationToken) =>
        (await enrolments.EnrolAsync(offeringId, request, cancellationToken))
        .ToActionResult(this, created => StatusCode(StatusCodes.Status201Created, created));

    /// <summary>Withdraws, completes or re-activates an enrolment. 200; 409 for a move D11 does not allow.</summary>
    [HttpPatch("enrolments/{enrolmentId:guid}")]
    public async Task<IActionResult> ChangeStatus(Guid enrolmentId, ChangeEnrolmentStatusRequest request, CancellationToken cancellationToken) =>
        (await enrolments.ChangeStatusAsync(enrolmentId, request, cancellationToken)).ToActionResult(this);
}

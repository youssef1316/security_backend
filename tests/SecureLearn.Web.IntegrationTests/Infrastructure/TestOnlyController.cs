using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SecureLearn.Application.Common;
using SecureLearn.Domain.Exceptions;
using SecureLearn.Web.Extensions;
using ApiErrors = SecureLearn.Application.Common.Errors; // 'Errors' alone would resolve to the namespace SecureLearn.Web.Errors

namespace SecureLearn.Web.IntegrationTests.Infrastructure;

/// <summary>
/// Endpoints that exist ONLY inside the test host (AppFactory adds this assembly as an MVC application part).
/// They let tests force an exception, a validation failure or each Result kind through the real pipeline.
/// Nothing like this is registered in production code.
/// </summary>
// Anonymous and CSRF-exempt on purpose: these tests exercise error handling and validation, not authentication.
[ApiController]
[AllowAnonymous]
[IgnoreAntiforgeryToken]
[Route("api/_test")]
public sealed class TestOnlyController : ControllerBase
{
    public const string SecretText = "super-secret-internal-detail";

    [HttpGet("boom")]
    public IActionResult Boom() => throw new InvalidOperationException(SecretText);

    [HttpGet("domain")]
    public IActionResult Domain() => throw new DomainException("test.rule_broken");

    [HttpGet("result/ok")]
    public IActionResult ResultOk() => Result<string>.Ok("hello").ToActionResult(this);

    [HttpGet("result/created")]
    public IActionResult ResultCreated() =>
        Result<string>.Ok("hello").ToActionResult(this, value => StatusCode(StatusCodes.Status201Created, value));

    [HttpGet("result/nocontent")]
    public IActionResult ResultNoContent() => Result.Ok().ToActionResult(this);

    [HttpGet("result/{kind}")]
    public IActionResult ResultFail(string kind)
    {
        Error error = kind switch
        {
            "validation" => ApiErrors.Validation("test.invalid", "Invalid input.", new Dictionary<string, string[]> { ["name"] = ["Name is required."] }),
            "unauthorized" => ApiErrors.Unauthorized(),
            "forbidden" => ApiErrors.Forbidden(),
            "notfound" => ApiErrors.NotFound("test.not_found"),
            "conflict" => ApiErrors.Conflict(),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        return Result<string>.Fail(error).ToActionResult(this);
    }

    // Stands in for the real upload endpoints (S9) so the "upload" rate-limit policy can be tested now.
    [EnableRateLimiting("upload")]
    [HttpPost("upload-limited")]
    public IActionResult UploadLimited() => Ok();

    [HttpPost("validate")]
    public IActionResult Validate(TestRequest request) => Ok(new { received = request.Name });
}

public sealed record TestRequest(string? Name);

public sealed class TestRequestValidator : AbstractValidator<TestRequest>
{
    public TestRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(5);
    }
}

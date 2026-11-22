using SecureLearn.Application.Features.Auth;

namespace SecureLearn.Web.Contracts;

/// <summary>Login result: who signed in, plus a fresh antiforgery token (the old one was for an anonymous visitor).</summary>
public sealed record LoginResponse(MeDto User, string CsrfToken);

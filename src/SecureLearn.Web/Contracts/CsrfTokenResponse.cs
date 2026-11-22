namespace SecureLearn.Web.Contracts;

/// <summary>The antiforgery request token. The client keeps it in memory and sends it back as <c>X-XSRF-TOKEN</c>.</summary>
public sealed record CsrfTokenResponse(string Token);

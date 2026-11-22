using System.Net;
using Microsoft.AspNetCore.Http;
using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Infrastructure.Identity;

internal sealed class ClientContext(IHttpContextAccessor httpContextAccessor) : IClientContext
{
    public IPAddress? IpAddress => httpContextAccessor.HttpContext?.Connection.RemoteIpAddress;

    public string? UserAgent
    {
        get
        {
            var value = httpContextAccessor.HttpContext?.Request.Headers.UserAgent.ToString();
            return string.IsNullOrEmpty(value) ? null : value;
        }
    }

    // CorrelationIdMiddleware copies the (validated) correlation id into TraceIdentifier.
    public string? CorrelationId => httpContextAccessor.HttpContext?.TraceIdentifier;
}

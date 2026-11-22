using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using SecureLearn.Web.IntegrationTests.Infrastructure;

namespace SecureLearn.Web.IntegrationTests.Auth;

/// <summary>
/// A tiny browser stand-in: it keeps its own cookie jar and remembers the CSRF token.
///
/// Why not the built-in cookie handling? The session and antiforgery cookies are <c>Secure</c> and <c>__Host-</c>
/// prefixed. WebApplicationFactory talks to an in-memory server on <c>http://localhost</c>, and the standard cookie
/// container refuses to send Secure cookies over http. So the base address is <c>https://localhost</c> (the app then
/// sees an HTTPS request, as in production) and the cookies are handled explicitly here. That also lets a test
/// replay an old cookie after logout, and read the raw Set-Cookie headers to check the cookie flags.
/// </summary>
public sealed class ApiClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly Dictionary<string, string> _jar = new(StringComparer.Ordinal);

    public ApiClient(WebApplicationFactory<Program> factory)
    {
        _http = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
            AllowAutoRedirect = false,
        });
    }

    public string? CsrfToken { get; set; }

    public string? Cookie(string name) => _jar.TryGetValue(name, out var value) ? value : null;

    public void SetCookie(string name, string value) => _jar[name] = value;

    public void RemoveCookie(string name) => _jar.Remove(name);

    /// <summary>A second "browser" that holds the same cookies (for replaying a session after it was revoked).</summary>
    public ApiClient CloneWithSameCookies(WebApplicationFactory<Program> factory)
    {
        var clone = new ApiClient(factory) { CsrfToken = CsrfToken };
        foreach (var pair in _jar)
        {
            clone._jar[pair.Key] = pair.Value;
        }

        return clone;
    }

    public async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string url, object? body = null, bool withCsrf = true, IDictionary<string, string>? headers = null)
    {
        using var request = new HttpRequestMessage(method, url);
        if (headers is not null)
        {
            foreach (var (name, value) in headers)
            {
                request.Headers.TryAddWithoutValidation(name, value);
            }
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (_jar.Count > 0)
        {
            request.Headers.TryAddWithoutValidation("Cookie", string.Join("; ", _jar.Select(p => $"{p.Key}={p.Value}")));
        }

        if (withCsrf && CsrfToken is not null)
        {
            request.Headers.TryAddWithoutValidation("X-XSRF-TOKEN", CsrfToken);
        }

        var response = await _http.SendAsync(request);
        Absorb(response);
        return response;
    }

    /// <summary>Sends a ready-made body (for example <see cref="MultipartFormDataContent"/>) with the cookies and the CSRF header.</summary>
    public async Task<HttpResponseMessage> SendContentAsync(HttpMethod method, string url, HttpContent content, bool withCsrf = true)
    {
        using var request = new HttpRequestMessage(method, url) { Content = content };
        if (_jar.Count > 0)
        {
            request.Headers.TryAddWithoutValidation("Cookie", string.Join("; ", _jar.Select(p => $"{p.Key}={p.Value}")));
        }

        if (withCsrf && CsrfToken is not null)
        {
            request.Headers.TryAddWithoutValidation("X-XSRF-TOKEN", CsrfToken);
        }

        var response = await _http.SendAsync(request);
        Absorb(response);
        return response;
    }

    public Task<HttpResponseMessage> GetAsync(string url, IDictionary<string, string>? headers = null) =>
        SendAsync(HttpMethod.Get, url, headers: headers);

    public Task<HttpResponseMessage> PostAsync(string url, object? body = null, bool withCsrf = true) =>
        SendAsync(HttpMethod.Post, url, body ?? new { }, withCsrf);

    public Task<HttpResponseMessage> DeleteAsync(string url) => SendAsync(HttpMethod.Delete, url);

    /// <summary>GET /api/auth/csrf and remember the token (and the antiforgery cookie).</summary>
    public async Task FetchCsrfAsync()
    {
        using var response = await GetAsync("/api/auth/csrf");
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        CsrfToken = json.GetProperty("token").GetString();
    }

    /// <summary>Fetches a CSRF token if needed, logs in, and stores the fresh token from the response. Returns the response.</summary>
    public async Task<HttpResponseMessage> LoginAsync(string email, string password)
    {
        if (CsrfToken is null)
        {
            await FetchCsrfAsync();
        }

        var response = await PostAsync("/api/auth/login", new { email, password });
        if (response.IsSuccessStatusCode)
        {
            var json = await ReadAsync(response);
            CsrfToken = json.GetProperty("csrfToken").GetString();
        }

        return response;
    }

    public static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    public void Dispose() => _http.Dispose();

    // Applies Set-Cookie headers the way a browser would (a deletion removes the cookie).
    private void Absorb(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var headers))
        {
            return;
        }

        foreach (var header in headers)
        {
            var parts = header.Split(';', StringSplitOptions.TrimEntries);
            var pair = parts[0].Split('=', 2);
            if (pair.Length != 2)
            {
                continue;
            }

            var expired = parts.Any(p => p.StartsWith("expires=", StringComparison.OrdinalIgnoreCase)
                    && DateTimeOffset.TryParse(p["expires=".Length..], out var at) && at < DateTimeOffset.UtcNow)
                || parts.Any(p => p.Equals("max-age=0", StringComparison.OrdinalIgnoreCase));
            if (expired || pair[1].Length == 0)
            {
                _jar.Remove(pair[0]);
            }
            else
            {
                _jar[pair[0]] = pair[1];
            }
        }
    }
}

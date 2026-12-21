namespace Slotly.Api.Identity;

/// <summary>
/// Cookie mode for the dashboard SPA. A browser client that sends <c>X-Slotly-Session: cookie</c> on
/// sign-in, signup or refresh gets its refresh token in an httpOnly cookie instead of the JSON body, so
/// script on the page (including injected script) can never read it. The access token is still returned
/// in the body: the SPA keeps it in memory only and sends it as a Bearer header.
/// <para>
/// Refresh and sign-out read the token from the body first and fall back to the cookie, so API clients
/// and the integration tests that send it in the body are unchanged. The cookie is SameSite=Strict and
/// scoped to <c>/api/auth</c>, so it is never sent to any other route or from another site; the refresh
/// response itself is unreadable cross-origin, which is what makes a cookie-authenticated refresh
/// endpoint safe from CSRF.
/// </para>
/// </summary>
public static class BrowserSession
{
    public const string ModeHeader = "X-Slotly-Session";
    public const string CookieMode = "cookie";
    public const string RefreshCookie = "slotly_rt";
    public const string CookiePath = "/api/auth";

    public static bool WantsCookie(HttpContext http) =>
        string.Equals(http.Request.Headers[ModeHeader], CookieMode, StringComparison.OrdinalIgnoreCase);

    /// <summary>The refresh token from the body if given, else from the session cookie.</summary>
    public static string? RefreshTokenFrom(HttpContext http, string? fromBody) =>
        !string.IsNullOrWhiteSpace(fromBody) ? fromBody : http.Request.Cookies[RefreshCookie];

    /// <summary>In cookie mode, moves the refresh token from the response body into the cookie.</summary>
    public static TokenResponse Deliver(HttpContext http, TokenResponse tokens)
    {
        if (!WantsCookie(http))
        {
            return tokens;
        }

        http.Response.Cookies.Append(RefreshCookie, tokens.RefreshToken, new CookieOptions
        {
            HttpOnly = true,
            Secure = true, // browsers treat http://localhost as a secure context, so dev works too
            SameSite = SameSiteMode.Strict,
            Path = CookiePath,
            Expires = new DateTimeOffset(DateTime.SpecifyKind(tokens.RefreshTokenExpiresAtUtc, DateTimeKind.Utc)),
            IsEssential = true,
        });

        return tokens with { RefreshToken = string.Empty };
    }

    /// <summary>Expires the session cookie, if the request carried one.</summary>
    public static void Clear(HttpContext http)
    {
        if (!http.Request.Cookies.ContainsKey(RefreshCookie))
        {
            return;
        }

        http.Response.Cookies.Delete(RefreshCookie, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = CookiePath,
        });
    }
}

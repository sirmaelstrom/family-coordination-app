namespace FamilyCoordinationApp.Authorization;

/// <summary>
/// The Content-Security-Policy the app sends on every response, framing rule included. HSTS is UseHsts's
/// (Program.cs). The policy lives here rather than in the host's proxy, so it ships and is tested with the code it
/// describes.
/// </summary>
public static class SecurityHeaders
{
    /// <summary>
    /// Scripts and styles allow 'unsafe-inline' for the SPA shell's inline scripts (app.html and SvelteKit's start
    /// script), the Razor layout's theme script and inline style attributes. Google Fonts serves the Razor pages'
    /// font. Recipe images may come from any https URL. Nothing evaluates strings, so there is no 'unsafe-eval'.
    /// </summary>
    public const string ContentSecurityPolicy =
        "default-src 'self'; " +
        "script-src 'self' 'unsafe-inline'; " +
        "style-src 'self' 'unsafe-inline' https://fonts.googleapis.com; " +
        "font-src 'self' https://fonts.gstatic.com; " +
        "img-src 'self' data: blob: https:; " +
        "connect-src 'self'; " +
        "frame-ancestors 'self'; " +
        "base-uri 'self'; " +
        "object-src 'none'";

    /// <summary>Sets the policy as the response starts, so a response the exception handler rewrites keeps it.</summary>
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.Use(static (context, next) =>
        {
            context.Response.OnStarting(static state =>
            {
                ((HttpResponse)state).Headers.ContentSecurityPolicy = ContentSecurityPolicy;
                return Task.CompletedTask;
            }, context.Response);
            return next(context);
        });
}

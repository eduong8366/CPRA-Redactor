namespace Redactor.Api.Common;

/// <summary>
/// Security headers on every response. The Content-Security-Policy allows only this site's own files, so text
/// from an uploaded document could not run as a script or send data elsewhere even if it were ever rendered as
/// HTML. See ADR 0014.
/// </summary>
internal static class SecurityHeaders
{
    public static readonly string ContentSecurityPolicy = string.Join("; ",
        "default-src 'self'",
        "script-src 'self'",

        // Angular adds component styles as <style> elements at run time.
        "style-src 'self' 'unsafe-inline'",

        // The pdf.js worker, /pdfjs/pdf.worker.min.mjs.
        "worker-src 'self'",
        "object-src 'none'",
        "base-uri 'self'",
        "form-action 'self'",
        "frame-ancestors 'none'");

    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) => app.Use((context, next) =>
    {
        // Set when the response starts, because the exception handler clears headers set earlier.
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers.ContentSecurityPolicy = ContentSecurityPolicy;
            headers.XContentTypeOptions = "nosniff";
            headers["Referrer-Policy"] = "no-referrer";
            return Task.CompletedTask;
        });
        return next(context);
    });
}

namespace FamilyCoordinationApp.Endpoints;

/// <summary>
/// Answers for <c>/_app/immutable/*</c> files this build does not have. A page left open across a deploy asks for them
/// the first time it opens a screen, and its older service worker both kept a 404 for good and hid the new version
/// from SvelteKit. The script answered here clears those saved copies and fails, so SvelteKit compares versions and
/// loads the screen from the new build.
/// </summary>
public static class MissingBuildFile
{
    /// <summary>
    /// A browser may answer that load with its own copy of the old page. That page fails here straight away, and a
    /// reload always asks the server. Only a page opened seconds ago is reloaded: nobody has typed in it yet.
    /// </summary>
    internal const string Script =
        """
        for (const name of (await globalThis.caches?.keys()) ?? []) await caches.delete(name);
        const KEY = 'missingBuildFile';
        const [times, at] = JSON.parse(sessionStorage.getItem(KEY) ?? '[0,0]');
        const again = Date.now() - at < 60000 ? times + 1 : 1;
        sessionStorage.setItem(KEY, JSON.stringify([again, Date.now()]));
        if (again > 1 && again < 4 && performance.now() < 10000) {
          location.reload();
          await new Promise(() => {});
        }
        throw new Error('This screen belongs to an older version of the app.');

        """;

    /// <summary>Goes after the static files, which have already answered for every file the build does have.</summary>
    public static IApplicationBuilder UseMissingBuildFiles(this IApplicationBuilder app) =>
        app.Map("/_app/immutable", static missing => missing.Run(AnswerAsync));

    private static Task AnswerAsync(HttpContext context)
    {
        var file = context.Request.Path.Value ?? "";
        var isScript = file.EndsWith(".js", StringComparison.Ordinal);
        // A screen's style sheets load before its script, and one that fails stops the script from running.
        var isStyle = file.EndsWith(".css", StringComparison.Ordinal);
        if (!HttpMethods.IsGet(context.Request.Method) || !(isScript || isStyle))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        }

        context.Response.Headers.CacheControl = "no-store";
        context.Response.ContentType = isScript ? "text/javascript; charset=utf-8" : "text/css; charset=utf-8";
        return context.Response.WriteAsync(isScript ? Script : "", context.RequestAborted);
    }
}

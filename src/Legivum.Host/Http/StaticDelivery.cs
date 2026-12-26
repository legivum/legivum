using System.IO.Compression;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Net.Http.Headers;

namespace Legivum.Host.Http;

internal static class StaticDelivery
{
    private const string ShellFileName = "index.html";
    private const string ImmutableAssetPrefix = "/assets/";
    private const string TextRecognitionPrefix = "/ocr/";
    private const string ImmutableCacheControl =
        "public, max-age=31536000, immutable";
    private const string ShellCacheControl = "no-cache";

    private static readonly string[] ReservedPrefixes =
    [
        "/.well-known/",
        "/api/",
        "/connect/",
        "/health/",
        "/openapi/",
    ];

    private static readonly string[] ReservedExactPaths =
    [
        "/health/live",
        "/health/ready",
        "/mcp",
    ];

    internal static IServiceCollection AddLegivumStaticDelivery(
        this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddResponseCompression(options =>
        {
            // Safe over HTTPS here: only public program files pass through it,
            // never an answer that holds a secret beside a caller's input.
            options.EnableForHttps = true;
            options.Providers.Add<BrotliCompressionProvider>();
            options.Providers.Add<GzipCompressionProvider>();
            options.MimeTypes = ["text/javascript", "text/css", "image/svg+xml"];
        });
        services.Configure<BrotliCompressionProviderOptions>(options =>
            options.Level = CompressionLevel.Fastest);
        services.Configure<GzipCompressionProviderOptions>(options =>
            options.Level = CompressionLevel.Fastest);
        return services;
    }

    internal static IApplicationBuilder UseLegivumStaticDelivery(
        this IApplicationBuilder app,
        IWebHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(environment);

        var webRoot = environment.WebRootFileProvider;

        app.UseWhen(
            static context => IsProgramFile(context.Request.Path),
            static branch => branch.UseResponseCompression());
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = webRoot,
            ServeUnknownFileTypes = false,
            OnPrepareResponse = ApplyAssetCaching,
        });

        return app;
    }

    internal static void MapLegivumSpaFallback(
        this WebApplication app,
        IWebHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(environment);

        var shell = environment.WebRootFileProvider.GetFileInfo(ShellFileName);
        if (!shell.Exists)
        {
            return;
        }

        app.Use(async (context, next) =>
        {
            if (ShouldServeShell(context))
            {
                await ServeShellAsync(context, shell);
                return;
            }

            await next(context);
        });
    }

    private static bool IsProgramFile(PathString path) =>
        path.HasValue &&
        (path.Value!.StartsWith(ImmutableAssetPrefix, StringComparison.OrdinalIgnoreCase) ||
         path.Value.StartsWith(TextRecognitionPrefix, StringComparison.OrdinalIgnoreCase));

    private static bool ShouldServeShell(HttpContext context)
    {
        var request = context.Request;
        if (!HttpMethods.IsGet(request.Method)
            && !HttpMethods.IsHead(request.Method))
        {
            return false;
        }

        var path = request.Path;
        if (!path.HasValue)
        {
            return true;
        }

        var value = path.Value!;
        foreach (var prefix in ReservedPrefixes)
        {
            if (value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (value.StartsWith(
                ImmutableAssetPrefix,
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        foreach (var reserved in ReservedExactPaths)
        {
            if (string.Equals(
                    value,
                    reserved,
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static async Task ServeShellAsync(
        HttpContext context,
        IFileInfo shell)
    {
        var response = context.Response;
        response.StatusCode = StatusCodes.Status200OK;
        response.ContentType = "text/html; charset=utf-8";
        response.Headers.CacheControl = ShellCacheControl;
        response.ContentLength = shell.Length;

        if (HttpMethods.IsHead(context.Request.Method))
        {
            return;
        }

        await response.SendFileAsync(shell, context.RequestAborted);
    }

    private static void ApplyAssetCaching(StaticFileResponseContext context)
    {
        var headers = context.Context.Response.GetTypedHeaders();
        var path = context.Context.Request.Path;

        if (path.HasValue
            && path.Value!.StartsWith(
                ImmutableAssetPrefix,
                StringComparison.OrdinalIgnoreCase))
        {
            context.Context.Response.Headers.CacheControl =
                ImmutableCacheControl;
            return;
        }

        headers.CacheControl = new()
        {
            NoCache = true,
        };
    }
}

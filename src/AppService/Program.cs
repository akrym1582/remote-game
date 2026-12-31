using System.Net;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Yarp.ReverseProxy.Forwarder;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
var settings = builder.Configuration;
var origin = settings["PublicOrigin"];
if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
    uri.UserInfo != "" || uri.GetLeftPart(UriPartial.Authority) != origin ||
    !Guid.TryParse(settings["OwnerObjectId"], out var owner) || owner == Guid.Empty)
    throw new InvalidOperationException("Check PublicOrigin and OwnerObjectId.");
var ip = IPAddress.Parse(settings["BackendIp"] ?? "");
if (ip.GetAddressBytes() is not ([10, _, _, _] or [172, >= 16 and <= 31, _, _] or [192, 168, _, _]))
    throw new InvalidOperationException("A private IPv4 address is required.");
var destination = $"https://{ip}:7444/";
using var cert = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(settings["BackendCertificate"] ?? ""));
var trust = new X509ChainPolicy {
    TrustMode = X509ChainTrustMode.CustomRootTrust, CustomTrustStore = { cert },
    RevocationMode = X509RevocationMode.NoCheck, DisableCertificateDownloads = true
};
using var client = new HttpMessageInvoker(new SocketsHttpHandler {
    UseProxy = false, UseCookies = false, AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(5),
    SslOptions = new SslClientAuthenticationOptions {
        CertificateChainPolicy = trust,
        RemoteCertificateValidationCallback = (_, peer, _, errors) => errors == SslPolicyErrors.None && cert.Equals(peer)
    }
});
var vm = new VmControl(settings);
builder.Services.AddHttpForwarder();
var app = builder.Build();
var forwarder = app.Services.GetRequiredService<IHttpForwarder>();
var config = new ForwarderRequestConfig {
    Version = HttpVersion.Version11, VersionPolicy = HttpVersionPolicy.RequestVersionExact,
    ActivityTimeout = TimeSpan.FromMinutes(2)
};
var transform = new GameHeaders(uri.Authority);
app.Use(async (ctx, next) => {
    var r = ctx.Request;
    var h = r.Headers;
    ctx.Response.Headers.CacheControl = "no-store";
    ctx.Response.Headers["Content-Security-Policy"] = $"default-src 'self'; script-src 'self' blob:; connect-src 'self' wss://{uri.Authority}; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
    // Windows App Service with built-in Authentication and HTTPS Only enabled.
    if (!settings.GetValue<bool>("WEBSITE_AUTH_ENABLED") ||
        !string.Equals("https://" + r.Host, origin, StringComparison.OrdinalIgnoreCase) ||
        (!r.IsHttps && h["X-Forwarded-Proto"] != "https") ||
        h["X-MS-CLIENT-PRINCIPAL-IDP"] != "aad" ||
        !Guid.TryParse(h["X-MS-CLIENT-PRINCIPAL-ID"], out var id) || id != owner ||
        ((r.Path.StartsWithSegments("/api") || !HttpMethods.IsGet(r.Method)) &&
          (h.Origin.ToString() != origin || r.QueryString.HasValue))) {
        ctx.Response.StatusCode = 403;
        return;
    }
    await next();
});
app.UseStaticFiles();
app.MapGet("/", () => Results.Redirect("/console.html"));
app.MapGet("/vm", (CancellationToken token) => vm.Send("instanceView", token));
app.MapPost("/vm/{operation}", (string operation, HttpContext ctx) =>
    operation is "start" or "deallocate" && ctx.Request.Headers["X-RG-Confirm"] == operation
        ? vm.Send(operation, ctx.RequestAborted)
        : Task.FromResult<IResult>(Results.BadRequest()));
app.Map("/api/{**path}", async (HttpContext ctx) => {
    var request = ctx.Request;
    var game = request.Cookies["__Host-rg"];
    foreach (var key in request.Headers.Keys.ToArray())
        if (!key.StartsWith("Sec-WebSocket-", StringComparison.OrdinalIgnoreCase) &&
            key.ToLowerInvariant() is not ("connection" or "upgrade" or "origin" or "accept" or "host"
                or "content-length" or "content-type" or "transfer-encoding"))
            request.Headers.Remove(key);
    if (game != null) request.Headers.Cookie = "__Host-rg=" + game;
    await forwarder.SendAsync(ctx, destination, client, config, transform);
});
app.Run();

sealed class GameHeaders(string authority) : HttpTransformer
{
    public override async ValueTask TransformRequestAsync(HttpContext ctx, HttpRequestMessage req,
        string destinationPrefix, CancellationToken token)
    {
        await base.TransformRequestAsync(ctx, req, destinationPrefix, token);
        req.Headers.Host = authority;
    }
}

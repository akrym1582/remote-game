using System.Net;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Yarp.ReverseProxy.Forwarder;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
var origin = builder.Configuration["PublicOrigin"];
if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) ||
    uri.Scheme != "https" || uri.GetLeftPart(UriPartial.Authority) != origin || uri.UserInfo != "")
    throw new InvalidOperationException("Set PublicOrigin to an HTTPS origin without a trailing slash.");

// Only the public part of the local host certificate belongs in IIS.
using var cert = X509CertificateLoader.LoadCertificateFromFile(
    Path.Combine(builder.Environment.ContentRootPath, "backend.cer"));
var policy = new X509ChainPolicy
{
    TrustMode = X509ChainTrustMode.CustomRootTrust,
    RevocationMode = X509RevocationMode.NoCheck,
    DisableCertificateDownloads = true
};
policy.CustomTrustStore.Add(cert);
using var client = new HttpMessageInvoker(new SocketsHttpHandler
{
    UseProxy = false,
    UseCookies = false,
    AllowAutoRedirect = false,
    ConnectTimeout = TimeSpan.FromSeconds(5),
    SslOptions = new SslClientAuthenticationOptions
    {
        CertificateChainPolicy = policy,
        RemoteCertificateValidationCallback = (_, peer, _, errors) =>
            errors == SslPolicyErrors.None && cert.Equals(peer)
    }
});
builder.Services.AddHttpForwarder();
var app = builder.Build();
var forwarder = app.Services.GetRequiredService<IHttpForwarder>();
var config = new ForwarderRequestConfig
{
    Version = HttpVersion.Version11,
    VersionPolicy = HttpVersionPolicy.RequestVersionExact,
    ActivityTimeout = TimeSpan.FromMinutes(2)
};
app.Run(async context =>
{
    var request = context.Request;
    if (!request.IsHttps || !string.Equals("https://" + request.Host, origin, StringComparison.OrdinalIgnoreCase))
    {
        context.Response.StatusCode = 403;
        return;
    }
    foreach (var name in request.Headers.Keys.Where(name =>
        name.StartsWith("X-Forwarded-", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Forwarded", StringComparison.OrdinalIgnoreCase)).ToArray())
        request.Headers.Remove(name);

    await forwarder.SendAsync(context, "https://localhost:7444/", client, config, HttpTransformer.Default);
});
app.Run();

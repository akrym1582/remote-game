using Microsoft.AspNetCore.Identity;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;

if (OperatingSystem.IsWindows() && args is ["pad-broker", var sid]) { await PadPipe.Serve(sid); return; }
if (OperatingSystem.IsWindows() && args is ["check-ffmpeg"])
{
    try
    {
        if (!Capture.HasFfmpegCapture())
            throw new InvalidOperationException("FFmpeg must provide ddagrab, h264_nvenc and h264_amf.");
        Console.WriteLine("FFmpeg capture and H.264 encoder modules are available.");
    }
    catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or
        BadImageFormatException or InvalidOperationException)
    {
        Console.Error.WriteLine(ex.Message);
        Environment.ExitCode = 1;
    }
    return;
}
var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RemoteGame", "password.hash");
var hasher = new PasswordHasher<string>();
if (args is ["password"])
{
    Console.Write("New password (12-128): ");
    var pwd = "";
    if (Console.IsInputRedirected)
        pwd = Console.ReadLine() ?? "";
    else
        while (true)
        {
            var k = Console.ReadKey(true);
            if (k.Key == ConsoleKey.Enter)
                break;
            if (k.Key == ConsoleKey.Backspace && pwd.Length > 0)
                pwd = pwd[..^1];
            else if (!char.IsControl(k.KeyChar))
                pwd += k.KeyChar;
        }
    if (pwd.Trim().Length < 12 || pwd.Length > 128)
        throw new ArgumentException("password length");
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, hasher.HashPassword("operator", pwd));
    return;
}
if (args is ["probe", var codec] && Settings.Codecs.Contains(codec))
{
    using var v = new Capture(new(codec, "WSS", 720, 30, 2, 5, 10, false, false, 0));
    Console.WriteLine(v.Device);
    using var f = File.Create(codec + ".bin");
    for (int i = 0; i < 90; i++)
    {
        var frame = v.Next(i == 0, 5);
        f.Write(frame);
        Thread.Sleep(33);
    }
    return;
}
if (!File.Exists(path))
{
    Console.Error.WriteLine("Run Host.exe password before starting.");
    Environment.ExitCode = 1;
    return;
}
var hash = File.ReadAllText(path);
bool CredentialsValid()
{
    try
    {
        return File.ReadAllText(path) == hash;
    }
    catch (IOException) { return false; }
    catch (UnauthorizedAccessException) { return false; }
}
var b = WebApplication.CreateBuilder(args);
b.Logging.ClearProviders();
b.WebHost.ConfigureKestrel(k => { k.Limits.MaxRequestBodySize = 4096; k.Limits.MaxConcurrentUpgradedConnections = 12; });
var iisBackend = b.Configuration.GetValue<bool>("IisBackend");
if (iisBackend)
{
    if (b.Configuration["Origin"] is null || b.Configuration.GetSection("Kestrel:Endpoints").Exists())
        throw new InvalidOperationException("IIS backend requires Origin and exclusive loopback binding.");
    b.WebHost.ConfigureKestrel(k => k.ListenLocalhost(7444, endpoint => endpoint.UseHttps()));
}
var app = b.Build();
var origin = new Uri(b.Configuration["Origin"] ?? "https://localhost:7443").GetLeftPart(UriPartial.Authority);
if (!origin.StartsWith("https://")) throw new ArgumentException("HTTPS required");
const string cookie = "__Host-rg";
var gate = new object();
Lease? active = null;
using var limit = new FixedWindowRateLimiter(new() { PermitLimit = 8, Window = TimeSpan.FromMinutes(1) });
app.UseWebSockets();
app.Use(async (c, next) =>
{
    var r = c.Request;
    c.Response.Headers["Content-Security-Policy"] = "default-src 'self'; script-src 'self' blob:; connect-src 'self' " + origin.Replace("https:", "wss:") + "; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
    c.Response.Headers.CacheControl = "no-store";
    c.Response.Headers["Referrer-Policy"] = "same-origin";
    if (iisBackend)
    {
        if (c.Connection.RemoteIpAddress is not { } ip || !System.Net.IPAddress.IsLoopback(ip) ||
            r.Host != new HostString("localhost", 7444))
        {
            c.Response.StatusCode = 403;
            return;
        }
        // Restore only the configured public authority, never a client-supplied header.
        r.Host = HostString.FromUriComponent(new Uri(origin));
    }
    if (!r.IsHttps || !string.Equals("https://" + r.Host, origin, StringComparison.OrdinalIgnoreCase) ||
    (r.Path.StartsWithSegments("/api") && (r.Headers.Origin.ToString() != origin || r.QueryString.HasValue)))
    {
        c.Response.StatusCode = 403;
        return;
    }
    if (!CredentialsValid())
    {
        app.Lifetime.StopApplication();
        c.Response.StatusCode = 403;
        return;
    }
    await next();
});
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapPost("/api/login", (HttpContext c, Login body) =>
{
    using var attempt = limit.AttemptAcquire();
    if (!attempt.IsAcquired)
        return Results.StatusCode(429);
    if (body.Password is not { Length: >= 12 and <= 128 } || hasher.VerifyHashedPassword("operator", hash, body.Password) == PasswordVerificationResult.Failed)
        return Results.Unauthorized();
    lock (gate)
    {
        if (active?.Alive == true && active.Id != c.Request.Cookies[cookie])
            return Results.Conflict();
        active?.Stop();
        active = new();
        c.Response.Cookies.Append(cookie, active.Id, new()
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            MaxAge = TimeSpan.FromHours(1)
        });
        return Results.Ok(new
        {
            linuxHost = LinuxHost.Enabled,
            linuxRtc = LinuxHost.Enabled && File.Exists(Path.Combine(AppContext.BaseDirectory, "rtc")),
            linuxPad = LinuxHost.Enabled && Environment.GetEnvironmentVariable("RemoteGamePad") == "1",
            wayland = LinuxHost.UsesPortal,
            linuxAudio = LinuxHost.Enabled && LinuxHost.Monitor != null,
            min = 2,
            max = 30,
            heights = new[] { 540, 720, 1080 },
            fps = new[] { 30, 60, 90, 120 },
            ice = JsonSerializer.Deserialize<JsonElement>(b.Configuration["Ice"] ?? "[]")
        });
    }
});
bool Own(HttpContext c) => active?.Alive == true && c.Request.Cookies[cookie] == active.Id;
app.MapPost("/api/logout", (HttpContext c) =>
{
    lock (gate)
    {
        if (!Own(c))
            return Results.Unauthorized();
        active!.Stop();
        active = null;
        c.Response.Cookies.Delete(cookie, new()
        {
            Secure = true,
            Path = "/"
        });
        return Results.Ok();
    }
});
int generation = 0;
app.MapPost("/api/start", (HttpContext c, Settings s) =>
{
    lock (gate)
    {
        if (!Own(c))
            return Results.Unauthorized();
        if (!s.Valid || LinuxHost.Enabled && !LinuxHost.Supports(s))
            return Results.BadRequest("unsupported settings");
        var stream = active!.Replace(s, ++generation);
        return Results.Ok(new
        {
            generation,
            settings = s,
            tickets = stream.Tickets.Snapshot()
        });
    }
});
app.Map("/api/ws/{role}", async (HttpContext c, string role) =>
{
    StreamRun run;
    lock (gate)
    {
        if (!Own(c) || active!.Run is null || !c.WebSockets.IsWebSocketRequest)
        {
            c.Response.StatusCode = 401;
            return;
        }
        run = active.Run;
    }
    using var ws = await c.WebSockets.AcceptWebSocketAsync();
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(c.RequestAborted, run.Token);
    timeout.CancelAfter(5000);
    try
    {
        var ticket = Encoding.UTF8.GetString(await Wire.Receive(ws, 64, timeout.Token));
        lock (gate)
        {
            if (!Own(c) || active!.Run != run || !run.Tickets.Take(role, ticket))
                return;
        }
        timeout.CancelAfter(Timeout.Infinite);
        using var reg = timeout.Token.Register(run.Stop);
        await run.Attach(role, ws);
    }
    catch (Exception ex) when (ex is IOException or OperationCanceledException or WebSocketException or InvalidDataException) { }
});
app.Lifetime.ApplicationStopping.Register(() => { lock (gate) active?.Stop(); });
using var watch = new Timer(_ =>
{
    lock (gate)
    {
        if (active != null && (!active.Alive || !CredentialsValid()))
        {
            active.Stop();
            active = null;
        }
    }
}, null, 1000, 1000);
MaestroLauncher.Start();
app.Run();

record Login(string Password);
class Lease
{
    public string Id { get; } = Tickets.New();
    readonly DateTime until = DateTime.UtcNow.AddHours(1);
    readonly long initialDeadline = Environment.TickCount64 + StreamRun.ReconnectMs;
    public StreamRun? Run { get; private set; }
    public bool Alive => DateTime.UtcNow < until &&
        (Run?.WithinLease ?? Environment.TickCount64 < initialDeadline);

    public void Stop() => Run?.Stop();

    public StreamRun Replace(Settings s, int g)
    {
        Run?.Stop();
        return Run = new(s, g);
    }
}

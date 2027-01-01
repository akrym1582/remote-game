using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using static Native;

if (args is ["--check-video", var file])
{
    try
    {
        using var input = File.OpenRead(file);
        if (input.Length is <= 0 or > 4194304) throw new InvalidDataException("Invalid H.264 sample size");
        var frame = new byte[28 + (int)input.Length];
        input.ReadExactly(frame.AsSpan(28));
        using var player = new Player(960, 540, "H264", false);
        player.Start(sound: false, gpu: false);
        if (!player.Decode(frame, frame.Length - 28, key: true) || !player.Present())
            throw new InvalidDataException("Sample did not produce a visible H.264 frame");
        Console.WriteLine("H.264 decode and SDL2 presentation OK");
        return 0;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine(ex.Message);
        return 1;
    }
}

if (args.Length == 0 || !Uri.TryCreate(args[0], UriKind.Absolute, out var host) ||
    host.Scheme != "https" || host.UserInfo != "" || host.PathAndQuery != "/" || host.Fragment != "" ||
    args.Count(a => a is "--60fps" or "--90fps" or "--120fps") > 1 ||
    args.Count(a => a is "--av1" or "--hevc") > 1 ||
    args.Count(a => a is "--rtc" or "--wss") > 1 ||
    (args.Contains("--rtc") && (args.Contains("--av1") || args.Contains("--hevc"))) ||
    (args.Contains("--pad") && args.Contains("--xinput")) ||
    args.Skip(1).Any(arg => arg is not ("--mute" or "--1080p" or "--60fps" or "--rtc" or "--wss" or "--gpu" or "--pad" or "--xinput"
        or "--90fps" or "--120fps" or "--vsync" or "--auto" or "--stats" or "--av1" or "--hevc")))
{
    Console.Error.WriteLine("RemoteGame.Desktop https://host:7443 [--mute] [--1080p] [--60fps | --90fps | --120fps] [--rtc | --wss] [--av1 | --hevc] [--gpu] [--vsync] [--auto] [--stats] [--pad | --xinput]");
    return 2;
}
int height = args.Contains("--1080p") ? 1080 : 720, width = height * 16 / 9;
int fps = args.Contains("--120fps") ? 120 : args.Contains("--90fps") ? 90 : args.Contains("--60fps") ? 60 : 30;
string codec = args.Contains("--av1") ? "AV1" : args.Contains("--hevc") ? "H265" : "H264";
bool adaptive = args.Contains("--auto"), stats = args.Contains("--stats");
var origin = host.GetLeftPart(UriPartial.Authority);
var cookies = new CookieContainer();
using var http = new HttpClient(new HttpClientHandler { CookieContainer = cookies, AllowAutoRedirect = false })
    { BaseAddress = host, Timeout = TimeSpan.FromSeconds(8) };
http.DefaultRequestHeaders.Add("Origin", origin);
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
bool loggedIn = false;
try
{
    var login = Post("login", new { password = Password() });
    loggedIn = true;
    bool forceRtc = args.Contains("--rtc");
    bool rtcSupported = !login.TryGetProperty("linuxHost", out var linuxHost) || !linuxHost.GetBoolean()
        || login.TryGetProperty("linuxRtc", out var linuxRtc) && linuxRtc.GetBoolean();
    bool automatic = !forceRtc && !args.Contains("--wss") && codec == "H264" && rtcSupported;
    bool useRtc = forceRtc || automatic;
    try
    {
        Play(login, useRtc, automatic);
    }
    catch (RtcUnavailable) when (automatic && !stop.IsCancellationRequested)
    {
        Console.Error.WriteLine("WebRTC unavailable. Switching to WSS. Click the video to resume input.");
        Play(login, false, false);
    }
    return 0;
}
catch (Exception) when (stop.IsCancellationRequested) { return 0; }
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
finally
{
    if (loggedIn)
        try { using var reply = http.PostAsync("api/logout", null).GetAwaiter().GetResult(); }
        catch (HttpRequestException) { }
        catch (OperationCanceledException) { }
}

void Play(JsonElement login, bool useRtc, bool automatic)
{
    using var attempt = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
    using var control = new ClientWebSocket();
    using var video = new ClientWebSocket();
    using var audio = new ClientWebSocket();
    using var player = new Player(width, height, codec, args.Contains("--vsync"));
    using var rtc = useRtc ? OpenReceiver() : null;
    var decodeTime = new Timings();
    var drawTime = new Timings();
    bool armed = false;
    string? route = useRtc ? null : "WSS";
    bool sound = !args.Contains("--mute") && (!login.TryGetProperty("linuxHost", out var linux)
        || !linux.GetBoolean() || login.GetProperty("linuxAudio").GetBoolean());
    if (codec != "H264" && login.TryGetProperty("linuxHost", out var isLinux) && isLinux.GetBoolean())
        throw new InvalidOperationException("Linux host requires H.264");

    byte[]? offer = null;
    if (rtc != null)
    {
        try
        {
            rtc.Write(new { ice = login.GetProperty("ice"), audio = sound, reportRoute = true });
            offer = rtc.Offer(stop.Token).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException)
        {
            throw new RtcUnavailable("WebRTC offer unavailable", ex);
        }
    }
    var start = Post("start", new { mode = rtc == null ? "WSS" : "RTC", codec, height, fps, min = 2,
        target = adaptive ? (height == 1080 ? 12 : 6) : 4, max = adaptive ? 30 : 6, auto = adaptive,
        adaptiveResolution = adaptive, shortAudio = true, audio = sound, display = 0 });
    int generation = start.GetProperty("generation").GetInt32();
    var tickets = start.GetProperty("tickets");
    Task Connect(ClientWebSocket socket, string role) => Open(socket, role, tickets.GetProperty(role).GetString()!);
    if (offer != null)
    {
        Connect(control, "control").GetAwaiter().GetResult();
        control.SendAsync(offer, WebSocketMessageType.Text, true, stop.Token).GetAwaiter().GetResult();
    }
    else Task.WhenAll(Connect(control, "control"), Connect(video, "video"),
        sound ? Connect(audio, "audio") : Task.CompletedTask).GetAwaiter().GetResult();

    player.Start(sound, args.Contains("--gpu"));
    using var writer = new ControlWriter(control);
    using var controller = args.Contains("--pad") || args.Contains("--xinput")
        ? new PadSampler(args.Contains("--xinput"), writer) : null;
    var picture = new byte[4194304 + 28];
    var spare = new byte[picture.Length];
    var samples = new byte[4096 + 28];
    var messages = new byte[65536];
    using var arrival = new AutoResetEvent(false);
    Task<int> Media(byte[] data)
    {
        var read = rtc?.Read(data, generation, attempt.Token) ?? Receive(video, data, attempt.Token);
        if (!read.IsCompleted)
            _ = read.ContinueWith(_ =>
            {
                try { arrival.Set(); } catch (ObjectDisposedException) { }
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return read;
    }
    var nextVideo = Media(picture);
    var nextAudio = sound && rtc == null ? Receive(audio, samples, attempt.Token) : null;
    var nextMessage = Receive(control, messages, attempt.Token, WebSocketMessageType.Text);
    long ping = 0, heartbeat = 0, lastFrame = Environment.TickCount64;
    int queue = 0, rtt = 0, skipped = 0;
    int presented = 0, totalPresented = 0;
    long firstPresent = 0;
    long statsStart = Environment.TickCount64;
    long keyRequest = 0;
    Event? motion = null;
    long nextMotion = 0;
    bool ready = false, shown = false, quit = false;
    bool wayland = login.TryGetProperty("wayland", out var portal) && portal.GetBoolean();
    int startupTimeout = automatic && !wayland ? 10000 : 60000;
    try
    {
        while (!quit && !stop.IsCancellationRequested)
        {
            long now = Environment.TickCount64;
            if (nextMessage.IsCompleted)
            {
                var msg = JsonSerializer.Deserialize<JsonElement>(messages.AsSpan(0, nextMessage.GetAwaiter().GetResult()));
                if (msg.TryGetProperty("pong", out var pong))
                {
                    rtt = (int)Math.Clamp(now - pong.GetInt64(), 0, 60_000);
                    if (stats && msg.TryGetProperty("hostMs", out var hostMs))
                    {
                        double renderFPS = Math.Round(1000d * presented / Math.Max(1, now - statsStart), 1);
                        double meanRenderFPS = totalPresented > 1 ?
                            Math.Round(1000d * (totalPresented - 1) / Math.Max(1, lastFrame - firstPresent), 1) : 0;
                        Console.Error.WriteLine(JsonSerializer.Serialize(new { hostMs, rtt, renderFPS, meanRenderFPS, route, backend = player.Backend,
                            decodeMs = decodeTime.Snapshot(), drawMs = drawTime.Snapshot(), skipped, audioQueueMs = player.AudioQueueMs }));
                        statsStart = now;
                        presented = 0;
                    }
                }
                if (msg.TryGetProperty("error", out var error)) throw new InvalidOperationException(error.GetString());
                if (msg.TryGetProperty("answer", out var answer) && rtc != null)
                {
                    rtc.Write(answer);
                    lastFrame = now; // Count the media timeout after the host answers.
                }
                if (armed && msg.TryGetProperty("rumble", out var vibration)) controller?.Rumble(vibration.GetUInt16());
                if (msg.TryGetProperty("ready", out var state)) ready = state.GetBoolean();
                if (controller != null && msg.TryGetProperty("padBackend", out var backend))
                    Console.Error.WriteLine($"Host controller: {backend.GetString()}");
                nextMessage = Receive(control, messages, attempt.Token, WebSocketMessageType.Text);
            }
            if (nextAudio?.IsCompleted == true)
            {
                player.Audio(samples, Payload(samples, nextAudio.GetAwaiter().GetResult(), 2, generation));
                nextAudio = Receive(audio, samples, attempt.Token);
            }
            if (now - lastFrame > (shown ? 12000 : startupTimeout))
                throw new TimeoutException("Video timeout");
            if (rtc?.Route is string selected && selected != route)
            {
                route = selected;
                Console.Error.WriteLine($"Transport: WebRTC ({route})");
            }
            if (now >= ping)
            {
                int decode = (int)Math.Round(decodeTime.Snapshot()?.P50 ?? 0);
                Send(JsonSerializer.SerializeToUtf8Bytes(new { ping = now, rtt, loss = 0, queue, decode }), WebSocketMessageType.Text);
                queue = 0;
                ping = now + 1000;
            }
            while (SDL_PollEvent(out var e) != 0)
            {
                if (e.type == 0x100) { quit = true; break; }
                if (e.type == 0x200 && e.windowEvent == 13 || e.type == 0x300 && e.scan == 41)
                {
                    controller?.Arm(false);
                    if (armed) Send([1, 0]);
                    motion = null;
                    armed = false;
                    player.SetArmed(false);
                    continue;
                }
                if (e.type == 0x300 && e.scan == 68 && e.repeat == 0) player.ToggleFull();
                if (!ready || !shown) continue;
                if (e.type == 0x401 && !armed)
                {
                    armed = true;
                    player.SetArmed(true);
                    Send([1, 1]);
                    controller?.Arm(true);
                    heartbeat = now + 100;
                }
                if (!armed) continue;
                if (e.type is 0x300 or 0x301 && e.repeat == 0 && Key(e.scan) is byte key)
                    Send([1, 4, key, (byte)(e.type == 0x300 ? 1 : 0)]);
                if (e.type == 0x400) motion = e;
                if (e.type is 0x401 or 0x402 && e.button is >= 1 and <= 3)
                {
                    motion = null;
                    Move(e);
                    Send([1, 5, (byte)(e.button - 1), (byte)(e.type == 0x401 ? 1 : 0)]);
                }
                if (e.type == 0x403 && e.x != 0) Send([1, 7, (byte)(e.x > 0 ? 1 : 0)]);
            }
            // Coalesce high-rate mice below the host's 500 input packets/s limit.
            if (armed && motion is Event latest && now >= nextMotion)
            {
                Move(latest);
                motion = null;
                nextMotion = now + (controller == null ? 3 : 6);
            }
            controller?.Pump(now);
            if (armed && now >= heartbeat) { Send([1, 1]); heartbeat = now + 100; }
            // Preserve H.264 references but avoid presenting stale frames. Bound catch-up
            // so a busy stream cannot starve keyboard, mouse or audio processing.
            bool present = false;
            int pictures = 0;
            for (int i = 0; i < 4 && nextVideo.IsCompleted; i++)
            {
                int size = nextVideo.GetAwaiter().GetResult();
                bool isAudio = rtc != null && sound && picture[1] == 2;
                int length = Payload(picture, size, isAudio ? (byte)2 : (byte)1, generation);
                nextVideo = Media(spare);
                if (isAudio) player.Audio(picture, length);
                else
                {
                    long startDecode = Stopwatch.GetTimestamp();
                    bool key = picture[2] != 0 || (rtc != null && player.NeedKey && HasIdr(picture.AsSpan(28, length)));
                    bool available = player.Decode(picture, length, key);
                    decodeTime.Record(Stopwatch.GetElapsedTime(startDecode).TotalMilliseconds);
                    if (present && available) skipped++;
                    present |= available;
                    // The WebRTC pipe also carries audio. Audio must not count as
                    // pending video and accidentally lower the selected resolution.
                    queue = Math.Max(queue, pictures++);
                }
                (picture, spare) = (spare, picture);
            }
            if (present)
            {
                long startDraw = Stopwatch.GetTimestamp();
                if (player.Present())
                {
                    presented++;
                    if (!shown && rtc == null) Console.Error.WriteLine("Transport: WSS");
                    if (!shown && rtc != null && route == null)
                        Console.Error.WriteLine("Transport: WebRTC (route unknown)");
                    shown = true;
                    lastFrame = Environment.TickCount64;
                    if (++totalPresented == 1) firstPresent = lastFrame;
                }
                drawTime.Record(Stopwatch.GetElapsedTime(startDraw).TotalMilliseconds);
            }
            if (player.NeedKey && now >= keyRequest)
            {
                Send("{\"key\":true}"u8.ToArray(), WebSocketMessageType.Text);
                keyRequest = now + 100;
            }
            if (!nextVideo.IsCompleted && !nextMessage.IsCompleted && nextAudio?.IsCompleted != true)
                arrival.WaitOne(1);
        }
    }
    catch (Exception ex) when (rtc != null && (ex is IOException or WebSocketException or TimeoutException))
    {
        throw new RtcUnavailable("WebRTC media or control connection ended", ex);
    }
    finally
    {
        controller?.Arm(false);
        if (armed && control.State == WebSocketState.Open)
            try { Send([1, 0]); } catch (IOException) { }
        attempt.Cancel();
    }

    void Move(Event e)
    {
        player.LogicalPosition(ref e);
        var move = new byte[] { 1, 6, 0, 0, 0, 0, 0 };
        BinaryPrimitives.WriteUInt16LittleEndian(move.AsSpan(3), Position(e.x, width));
        BinaryPrimitives.WriteUInt16LittleEndian(move.AsSpan(5), Position(e.y, height));
        Send(move);
    }

    void Send(byte[] packet, WebSocketMessageType type = WebSocketMessageType.Binary) => writer.Send(packet, type);
}

static Receiver OpenReceiver()
{
    try { return new Receiver(); }
    catch (System.ComponentModel.Win32Exception ex)
    {
        throw new RtcUnavailable("WebRTC receiver could not start", ex);
    }
}

JsonElement Post(string route, object body)
{
    using var response = http.PostAsJsonAsync("api/" + route, body, stop.Token).GetAwaiter().GetResult();
    response.EnsureSuccessStatusCode();
    return response.Content.ReadFromJsonAsync<JsonElement>(stop.Token).GetAwaiter().GetResult();
}

async Task Open(ClientWebSocket socket, string role, string ticket)
{
    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
    deadline.CancelAfter(10000);
    socket.Options.Cookies = cookies;
    socket.Options.SetRequestHeader("Origin", origin);
    var uri = new UriBuilder(host) { Scheme = "wss", Path = "/api/ws/" + role }.Uri;
    await socket.ConnectAsync(uri, deadline.Token);
    await socket.SendAsync(Encoding.ASCII.GetBytes(ticket), WebSocketMessageType.Text, true, deadline.Token);
}

async Task<int> Receive(ClientWebSocket socket, byte[] data, CancellationToken token, WebSocketMessageType type = WebSocketMessageType.Binary)
{
    int used = 0;
    while (used < data.Length)
    {
        var part = await socket.ReceiveAsync(data.AsMemory(used), token);
        if (part.MessageType != type)
            throw new IOException("Socket closed or invalid packet");
        used += part.Count;
        if (part.EndOfMessage) return used;
    }
    throw new InvalidDataException("Packet too large");
}

static bool HasIdr(ReadOnlySpan<byte> data)
{
    for (int i = 3; i < data.Length; ++i)
        if ((data[i] & 31) == 5 && data[i - 1] == 1 && data[i - 2] == 0 && data[i - 3] == 0) return true;
    return false;
}

static int Payload(byte[] data, int size, byte kind, int generation)
{
    if (size <= 28 || data[0] != 1 || data[1] != kind || BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(2)) > 1 ||
        BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4)) != generation ||
        BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(24)) != size - 28)
        throw new InvalidDataException("Invalid media header");
    return size - 28;
}

static string Password()
{
    Console.Write("Host password: ");
    if (Console.IsInputRedirected) return Console.ReadLine() ?? "";
    var value = new StringBuilder();
    while (true)
    {
        var k = Console.ReadKey(true);
        if (k.Key == ConsoleKey.Enter) { Console.WriteLine(); return value.ToString(); }
        if (k.Key == ConsoleKey.Backspace && value.Length > 0) value.Length--;
        else if (!char.IsControl(k.KeyChar)) value.Append(k.KeyChar);
    }
}

static ushort Position(int point, int extent) => (ushort)(Math.Clamp(point, 0, extent - 1) * 65535 / (extent - 1));
static byte? Key(int scan) => scan switch
{
    >= 4 and <= 29 => (byte)(scan + 61),
    >= 30 and <= 38 => (byte)(scan + 19), 39 => 48,
    >= 58 and <= 69 when scan != 68 => (byte)(scan + 54),
    40 => 13, 42 => 8, 43 => 9, 44 => 32, 45 => 189, 46 => 187, 47 => 219, 48 => 221,
    49 => 220, 51 => 186, 52 => 222, 53 => 192, 54 => 188, 55 => 190, 56 => 191,
    73 => 45, 74 => 36, 75 => 33, 76 => 46, 77 => 35, 78 => 34,
    79 => 39, 80 => 37, 81 => 40, 82 => 38,
    224 or 228 => 17, 225 or 229 => 16, 226 or 230 => 18, _ => null
};

sealed class RtcUnavailable(string message, Exception inner) : IOException(message, inner);

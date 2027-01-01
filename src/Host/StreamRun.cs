using System.Diagnostics;
using System.Net.WebSockets;
using System.Text.Json;

sealed class StreamRun(Settings s, int generation)
{
    static readonly SemaphoreSlim exclusive = new(1);
    readonly CancellationTokenSource stop = new(TimeSpan.FromSeconds(18));
    public CancellationToken Token => stop.Token;
    public readonly Tickets Tickets = new(s.Mode, s.Audio);
    public const int ReconnectMs = 30000;
    // Only this generation owns the deadline. An old capture may take time to shut down.
    long leaseDeadline = Environment.TickCount64 + ReconnectMs;
    public bool WithinLease => Environment.TickCount64 < Interlocked.Read(ref leaseDeadline);
    readonly TaskCompletionSource<WebSocket> video = new(TaskCreationOptions.RunContinuationsAsynchronously), audio = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly SemaphoreSlim ipc = new(1), controlWrite = new(1);
    readonly Stopwatch clock = new();
    readonly Quality quality = new(LinuxHost.UsesPortal ? s with { AdaptiveResolution = false } : s);
    int force = 1, rumble, rtcLoss, rtcJitter;
    volatile bool streaming;
    long sent, lastInput = -1000000, congestedUntil;
    double encode = -1, wait;
    string gpu = "N/A";
    Broker? input;
    IDesktopInput? linux;
    WebSocket control = null!;
    Process? rtc;
    public void Stop()
    {
        Interlocked.CompareExchange(ref leaseDeadline, Environment.TickCount64 + ReconnectMs, long.MaxValue);
        stop.Cancel();
        try { input?.Dispose(); }
        catch (IOException) { // Device lost during shutdown.
        }
    }
    async Task Notify(object obj)
    {
        await controlWrite.WaitAsync(Token);
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Token);
            deadline.CancelAfter(3000);
            await control.SendAsync(JsonSerializer.SerializeToUtf8Bytes(obj), WebSocketMessageType.Text, true, deadline.Token);
        }
        finally { controlWrite.Release(); }
    }
    public async Task Attach(string role, WebSocket ws)
    {
        if (role != "control")
        {
            (role == "video" ? video : audio).SetResult(ws);
            try
            {
                await Wire.Receive(ws, 1, Token);
            }
            finally { Stop(); }
            return;
        }
        control = ws;
        await exclusive.WaitAsync(Token);
        var jobs = new List<Task>();
        try
        {
            if (s.Mode == "RTC")
            {
                var offer = JsonSerializer.Deserialize<JsonElement>(await Wire.Receive(ws, 65536, Token));
                rtc = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsLinux() ? "rtc" : "rtc.exe")) { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, CreateNoWindow = true })!;
                var config = JsonSerializer.Serialize(new
                {
                    offer,
                    s.Codec,
                    s.Audio,
                    Ice = JsonSerializer.Deserialize<JsonElement>(Environment.GetEnvironmentVariable("Ice") ?? "[]")
                });
                await rtc.StandardInput.BaseStream.WriteAsync(System.Text.Encoding.UTF8.GetBytes(config + "\n"), Token);
                // Wait for the SDP answer before writing media into the bounded pipe.
                var line = await rtc.StandardOutput.ReadLineAsync(Token) ?? throw new IOException();
                var reply = JsonSerializer.Deserialize<JsonElement>(line);
                if (!reply.TryGetProperty("answer", out _))
                    throw new InvalidDataException();
                await Notify(reply);
                jobs.Add(Bridge());
            }
            else
            {
                await video.Task.WaitAsync(Token);
                if (s.Audio)
                    await audio.Task.WaitAsync(Token);
            }
            Token.ThrowIfCancellationRequested();
            int inputTimeout = Math.Clamp(int.TryParse(Environment.GetEnvironmentVariable("InputTimeout"), out var ms) ? ms : 250, 100, 1000);
            if (LinuxHost.Enabled)
            {
                var pad = new LinuxPad();
                try
                {
                    linux = LinuxHost.UsesPortal ? new Wayland(s) : new LinuxInput();
                    input = new Broker(pad, inputTimeout, linux);
                }
                catch
                {
                    pad.Dispose();
                    throw;
                }
            }
            else if (OperatingSystem.IsWindows())
            {
                var pad = WindowsGamepadBackend.Select(Environment.GetEnvironmentVariable("RemoteGameXbox"),
                    () => new XboxPad(value => Volatile.Write(ref rumble, value)),
                    () => OperatingSystem.IsWindows() ? new PadPipe() : throw new PlatformNotSupportedException(),
                    () => OperatingSystem.IsWindows() ? new PadPipe(maestro: true) : throw new PlatformNotSupportedException());
                input = new Broker(pad, inputTimeout);
                if (pad.SupportsRumble) jobs.Add(Feedback());
            }
            else
                throw new PlatformNotSupportedException();
            Interlocked.Exchange(ref leaseDeadline, long.MaxValue);
            Token.ThrowIfCancellationRequested();
            clock.Start();
            jobs.Add(Commands());
            jobs.Add(Watch());
            jobs.Add(Task.Run(Frames));
            if (s.Audio)
                jobs.Add(Task.Run(Sound));
            await await Task.WhenAny(jobs);
        }
        catch (Exception ex) when (!Token.IsCancellationRequested)
        {
            try
            {
                await Notify(new
                {
                    error = LinuxHost.Enabled ? "画面共有の許可・配信ツール・入力デバイスを確認してください" : ex is PlatformNotSupportedException ? "Windows 対話セッションが必要です" : rtc == null && s.Mode == "RTC" ? "RTC ブリッジ起動失敗" : "画面・GPU・経路を確認してください。ロック解除後に再接続してください"
                }).WaitAsync(TimeSpan.FromSeconds(1));
            }
            catch { }
        }
        finally
        {
            Stop();
            if (rtc != null)
            {
                try
                {
                    rtc.Kill();
                }
                catch (InvalidOperationException) { }
            }
            try
            {
                await Task.WhenAll(jobs);
            }
            catch { }
            rtc?.Dispose();
            exclusive.Release();
        }
    }
    async Task Feedback()
    {
        int last = 0;
        long refresh = 0;
        while (true)
        {
            await Task.Delay(20, Token);
            if (!input!.PadActive) Interlocked.Exchange(ref rumble, 0);
            int value = Volatile.Read(ref rumble);
            if (value == last && (value == 0 || Environment.TickCount64 < refresh)) continue;
            await Notify(new { rumble = value });
            last = value;
            refresh = Environment.TickCount64 + 150;
        }
    }
    async Task Watch()
    {
        while (true)
        {
            await Task.Delay(40, Token);
            input!.Tick();
        }
    }
    async Task Bridge()
    {
        while (await rtc!.StandardOutput.ReadLineAsync(Token) is string line)
        {
            var obj = JsonSerializer.Deserialize<JsonElement>(line);
            if (obj.TryGetProperty("pad", out var pad))
            {
                if (streaming)
                {
                    input?.Handle(pad.GetBytesFromBase64(), true);
                    Interlocked.Exchange(ref lastInput, Micros);
                }
            }
            else if (obj.TryGetProperty("videoLoss", out var loss))
            {
                Interlocked.Exchange(ref rtcLoss, Math.Clamp(loss.GetInt32(), 0, 100));
                Interlocked.Exchange(ref rtcJitter, Math.Clamp(obj.GetProperty("videoJitter").GetInt32(), 0, 60000));
            }
            else if (obj.TryGetProperty("key", out _))
                Interlocked.Exchange(ref force, 1);
            else
                await Notify(obj);
        }
    }
    async Task Commands()
    {
        long window = 0, lastFeedback = 0;
        int count = 0;
        var buffer = new byte[512];
        while (true)
        {
            int size = await Wire.ReceiveInto(control, buffer, Token);
            var p = buffer.AsSpan(0, size);
            long now = Environment.TickCount64;
            if (now - window >= 1000)
            {
                window = now;
                count = 0;
            }
            if (++count > 600)
                throw new InvalidDataException();
            if (p[0] == 1)
            {
                if (streaming)
                {
                    input!.Handle(p);
                    if (size > 1 && p[1] >= 3) Interlocked.Exchange(ref lastInput, Micros);
                }
                continue;
            }
            var msg = JsonSerializer.Deserialize<JsonElement>(p);
            if (msg.TryGetProperty("key", out _))
            {
                Interlocked.Exchange(ref force, 1);
                continue;
            }
            if (now - lastFeedback < 500)
                continue;
            lastFeedback = now;
            stop.CancelAfter(10000);
            int Metric(string name) => msg.TryGetProperty(name, out var value) && value.TryGetInt32(out int n)
                ? Math.Clamp(n, 0, 60000) : 0;
            quality.Feedback(Metric("rtt"), Math.Max(Interlocked.Exchange(ref backlog, 0) * 3, Metric("queue")),
                Math.Max(Metric("loss"), Interlocked.Exchange(ref rtcLoss, 0)),
                Math.Max(Metric("jitter"), Interlocked.Exchange(ref rtcJitter, 0)), Metric("decode"), wait);
            await Notify(new
            {
                pong = msg.GetProperty("ping").GetDouble(),
                mbps = quality.Mbps,
                height = quality.Current.Height,
                stale,
                hostMs = new { grab = grabTime.Snapshot(), encode = encodeTime.Snapshot(),
                    queue = queueTime.Snapshot(), read = readTime.Snapshot(), send = sendTime.Snapshot() },
                gpu,
                encode = encode < 0 ? (double?)null : encode,
                wait,
                sent,
                hid = input!.Ready
            });
        }
    }
    long Micros => clock.Elapsed.Ticks / 10;
    readonly Timings queueTime = new(), grabTime = new(), encodeTime = new(), sendTime = new(), readTime = new();
    int stale, backlog;
    async Task VideoSend(ReadOnlyMemory<byte> packet)
    {
        long start = Micros;
        await Send(packet);
        wait = (Micros - start) / 1000d;
        sendTime.Record(wait);
        if (wait > Math.Max(25, 1500d / s.Fps))
        {
            Interlocked.Exchange(ref backlog, 1);
            Interlocked.Exchange(ref congestedUntil, Micros + 500000);
        }
    }

    async Task Frames()
    {
        using var source = new VideoSource(linux);
        Task writing = Task.CompletedTask;
        long started = 0;
        uint seq = 0;
        bool needKey = true;
        long budget = 1_000_000 / s.Fps;
        try
        {
            while (!Token.IsCancellationRequested)
            {
                // DXGI and the X11 helper already pace acquisition. Do not add
                // another timer or read ahead when the network is backlogged.
                if (writing.IsCompleted || (source.Pull && Micros - started > budget))
                    await writing;
                if (source.Pull && Micros < Interlocked.Read(ref congestedUntil))
                {
                    await writing;
                    int pause = (int)((started + 2 * budget - Micros) / 1000);
                    if (pause > 0) await Task.Delay(pause, Token);
                }
                long before = Micros;
                bool request = Interlocked.Exchange(ref force, 0) != 0;
                var plan = quality.Current;
                var (packet, key) = await source.Read(plan, request || needKey, before - Interlocked.Read(ref lastInput) < budget, Token);
                long end = Micros;
                gpu = source.Device;
                readTime.Record((end - before) / 1000d);
                if (packet.Length == Wire.HeaderSize)
                {
                    needKey |= request;
                    await writing;
                    continue;
                }
                if (source.CaptureMs is double grab) grabTime.Record(grab);
                if (source.EncodeMs is double elapsed)
                {
                    encodeTime.Record(elapsed);
                    encode = elapsed;
                }
                if (!writing.IsCompleted && !source.Pull && Micros - started > 2 * budget)
                {
                    source.RecycleDropped();
                    // The unpausable CLI/portal producer must keep draining.
                    // After a discarded reference, resume only at a keyframe.
                    needKey = true;
                    stale++;
                    continue;
                }
                await writing;
                long queued = Micros - end;
                queueTime.Record(queued / 1000d);
                if (queued > (source.Pull ? budget : 2 * budget) || (needKey && !key))
                {
                    needKey = true;
                    stale++;
                    continue;
                }
                needKey = false;
                if (!streaming)
                {
                    streaming = true;
                    await Notify(new { ready = true, hid = input!.Ready,
                        padBackend = input.Backend });
                }
                long pts = Math.Max(0, end - (long)((source.EncodeMs ?? 0) * 1000));
                Wire.WriteHeader(packet.Span, 1, generation, ++seq, pts, (int)budget, key);
                started = Micros;
                writing = VideoSend(packet);
            }
        }
        finally { await writing; }
    }
    async Task Sound()
    {
        uint seq = 0;
        int duration = s.ShortAudio ? 10 : 20;
        while (LinuxHost.UsesPortal && !streaming)
            await Task.Delay(20, Token);
        while (!Token.IsCancellationRequested)
        {
            try
            {
                Task Push(Memory<byte> packet)
                {
                    Wire.WriteHeader(packet.Span, 2, generation, ++seq, Micros, duration * 1000, true);
                    return Send(packet);
                }
                if (linux != null)
                    await LinuxCapture.Sound(Push, duration, Token);
                else
                    await Audio.Pump(Push, duration, Token);
            }
            catch when (!Token.IsCancellationRequested) { await Notify(new { audioError = true }); await Task.Delay(3000, Token); }
        }
    }
    async Task Send(ReadOnlyMemory<byte> p)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Token);
        deadline.CancelAfter(1500);
        if (rtc == null)
        {
            var socket = await (p.Span[1] == 1 ? video : audio).Task;
            await socket.SendAsync(p, WebSocketMessageType.Binary, true, deadline.Token);
        }
        else
        {
            await ipc.WaitAsync(deadline.Token);
            try
            {
                await rtc.StandardInput.BaseStream.WriteAsync(p, deadline.Token);
            }
            finally { ipc.Release(); }
        }
        Interlocked.Add(ref sent, p.Length);
    }
}

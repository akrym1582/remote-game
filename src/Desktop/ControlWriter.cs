using System.Net.WebSockets;
using System.Threading.Channels;

// One ordered socket writer. Never block SDL event pumping on a TLS write or
// allow a disconnected client to replay a long backlog of old button presses.
sealed class ControlWriter : IDisposable
{
    readonly record struct Command(byte[] Data, WebSocketMessageType Type, long Created);
    readonly Channel<Command> queue = Channel.CreateBounded<Command>(
        new BoundedChannelOptions(24) { SingleReader = true });
    readonly ClientWebSocket socket;
    readonly Task writer;

    public ControlWriter(ClientWebSocket socket)
    {
        this.socket = socket;
        writer = Task.Run(Pump);
    }
    public void Send(byte[] packet, WebSocketMessageType type = WebSocketMessageType.Binary)
    {
        if (queue.Writer.TryWrite(new(packet, type, Environment.TickCount64))) return;
        socket.Abort();
        throw new IOException("Control connection stalled");
    }
    async Task Pump()
    {
        using var timeout = new CancellationTokenSource();
        try
        {
            await foreach (var item in queue.Reader.ReadAllAsync())
            {
                if (Environment.TickCount64 - item.Created > 200) throw new TimeoutException();
                timeout.CancelAfter(1000);
                await socket.SendAsync(item.Data.AsMemory(), item.Type, true, timeout.Token);
                timeout.CancelAfter(Timeout.Infinite);
            }
        }
        catch
        {
            queue.Writer.TryComplete();
            socket.Abort();
            throw;
        }
    }
    public void Dispose()
    {
        queue.Writer.TryComplete();
        try { writer.WaitAsync(TimeSpan.FromMilliseconds(300)).GetAwaiter().GetResult(); }
        catch { socket.Abort(); }
    }
}

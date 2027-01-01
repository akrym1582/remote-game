using System.Buffers.Binary;
using System.Diagnostics;
using System.Text.Json;

sealed class Receiver : IDisposable
{
    readonly Process child;
    readonly Stream output;
    public Receiver()
    {
        string name = OperatingSystem.IsWindows() ? "receiver.exe" : "receiver";
        child = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, name))
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
            CreateNoWindow = true
        })!;
        output = child.StandardOutput.BaseStream;
    }

    public void Write(object value)
    {
        child.StandardInput.WriteLine(JsonSerializer.Serialize(value));
        child.StandardInput.Flush();
    }

    public async Task<byte[]> Offer(CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(10000);
        var line = new byte[65536];
        // Until we send the answer the receiver can only write its SDP offer.
        int used = 0;
        while (used < line.Length)
        {
            int count = await output.ReadAsync(line.AsMemory(used), timeout.Token);
            if (count == 0) throw new EndOfStreamException("RTC receiver stopped before offer");
            int end = Array.IndexOf(line, (byte)'\n', used, count);
            if (end >= 0) return line[..end];
            used += count;
        }
        throw new InvalidDataException("Invalid RTC offer");
    }

    public async Task<int> Read(byte[] data, int generation, CancellationToken token)
    {
        await output.ReadExactlyAsync(data.AsMemory(0, 5), token);
        byte kind = data[0];
        int size = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(1));
        if (kind is not (1 or 2) || size <= 0 || size > (kind == 1 ? 4194304 : 4096))
            throw new InvalidDataException("Invalid RTC packet");
        Array.Clear(data, 0, 28);
        data[0] = 1;
        data[1] = kind;
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), generation);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(24), size);
        await output.ReadExactlyAsync(data.AsMemory(28, size), token);
        return 28 + size;
    }

    public void Dispose()
    {
        child.StandardInput.Close();
        if (!child.WaitForExit(500)) child.Kill();
        child.Dispose();
    }
}

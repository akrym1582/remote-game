// Keep Windows backend selection separate from the individual driver adapters.
static class WindowsGamepadBackend
{
    public static IGamepadBackend Select(string? mode, Func<IGamepadBackend> xbox, Func<IGamepadBackend> hid,
        Func<IGamepadBackend> maestro)
    {
        if (mode == "hidmaestro") return maestro();
        if (mode == "1") return xbox();
        if (mode is not (null or "" or "auto")) return hid();
        return TryOpen(xbox) ?? TryOpen(maestro) ?? hid();
    }

    static IGamepadBackend? TryOpen(Func<IGamepadBackend> open)
    {
        try
        {
            var pad = open();
            if (pad.Ready) return pad;
            pad.Dispose();
            return null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
    }
}

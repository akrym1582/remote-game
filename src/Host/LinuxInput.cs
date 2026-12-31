using System.Runtime.InteropServices;

interface IDesktopInput : IDisposable
{
    void Button(byte code, bool down);
    void Move(int x, int y, bool relative);
    void Scroll(bool up);
}

sealed class LinuxInput : IDesktopInput, IGamepadBackend
{
    const string X11 = "libX11.so.6", Xtst = "libXtst.so.6";
    [DllImport(X11)] static extern int XInitThreads();
    [DllImport(X11)] static extern nint XOpenDisplay(string name);
    [DllImport(X11)] static extern int XCloseDisplay(nint display);
    [DllImport(X11)] static extern int XDefaultScreen(nint display);
    [DllImport(X11)] static extern int XDisplayWidth(nint display, int screen);
    [DllImport(X11)] static extern int XDisplayHeight(nint display, int screen);
    [DllImport(X11)] static extern byte XKeysymToKeycode(nint display, nuint symbol);
    [DllImport(X11)] static extern int XFlush(nint display);
    [DllImport(Xtst)] static extern int XTestQueryExtension(nint display, out int eventBase, out int errorBase, out int major, out int minor);
    [DllImport(Xtst)] static extern int XTestFakeKeyEvent(nint display, uint key, int down, nuint delay);
    [DllImport(Xtst)] static extern int XTestFakeButtonEvent(nint display, uint button, int down, nuint delay);
    [DllImport(Xtst)] static extern int XTestFakeMotionEvent(nint display, int screen, int x, int y, nuint delay);
    [DllImport(Xtst)] static extern int XTestFakeRelativeMotionEvent(nint display, int x, int y, nuint delay);

    static readonly Lazy<bool> threaded = new(() => XInitThreads() != 0);
    readonly nint display;
    readonly int screen;
    readonly Dictionary<byte, byte> held = [];
    public int Width { get; }
    public int Height { get; }
    public bool Ready => false;

    public LinuxInput()
    {
        if (!threaded.Value)
            throw new InvalidOperationException("X11 threading unavailable.");
        display = XOpenDisplay(LinuxHost.Display);
        if (display == 0)
            throw new InvalidOperationException("X11 display unavailable.");
        try
        {
            if (XTestQueryExtension(display, out _, out _, out _, out _) == 0)
                throw new InvalidOperationException("XTEST unavailable.");
            screen = XDefaultScreen(display);
            Width = XDisplayWidth(display, screen);
            Height = XDisplayHeight(display, screen);
        }
        catch
        {
            XCloseDisplay(display);
            throw;
        }
    }

    public void Button(byte code, bool down)
    {
        if (code < 3)
            XTestFakeButtonEvent(display, code switch { 0 => 1u, 1 => 3u, _ => 2u }, down ? 1 : 0, 0);
        else if (down)
        {
            uint symbol = Symbol(code);
            if (symbol != 0 && XKeysymToKeycode(display, symbol) is var key && key != 0)
            {
                held[code] = key;
                XTestFakeKeyEvent(display, key, 1, 0);
            }
        }
        else if (held.Remove(code, out var key))
            XTestFakeKeyEvent(display, key, 0, 0);
        XFlush(display);
    }

    static uint Symbol(byte key) => key switch
    {
        >= 65 and <= 90 => (uint)(key + 32),
        >= 48 and <= 57 => key,
        >= 112 and <= 123 => (uint)(0xffbe + key - 112),
        8 => 0xff08, 9 => 0xff09, 13 => 0xff0d, 16 => 0xffe1, 17 => 0xffe3, 18 => 0xffe9,
        19 => 0xff13, 20 => 0xffe5, 27 => 0xff1b, 32 => 32,
        33 => 0xff55, 34 => 0xff56, 35 => 0xff57, 36 => 0xff50,
        37 => 0xff51, 38 => 0xff52, 39 => 0xff53, 40 => 0xff54,
        45 => 0xff63, 46 => 0xffff,
        186 => ';', 187 => '=', 188 => ',', 189 => '-', 190 => '.', 191 => '/',
        192 => '`', 219 => '[', 220 => '\\', 221 => ']', 222 => '\'',
        _ => 0
    };

    public void Move(int x, int y, bool relative)
    {
        if (relative)
            XTestFakeRelativeMotionEvent(display, (short)x, (short)y, 0);
        else
            XTestFakeMotionEvent(display, screen, (int)((long)x * (Width - 1) / 65535), (int)((long)y * (Height - 1) / 65535), 0);
        XFlush(display);
    }

    public void Scroll(bool up)
    {
        uint button = up ? 4u : 5u;
        XTestFakeButtonEvent(display, button, 1, 0);
        XTestFakeButtonEvent(display, button, 0, 0);
        XFlush(display);
    }

    public void Write(byte[] report) { }
    public void Dispose() => XCloseDisplay(display);
}

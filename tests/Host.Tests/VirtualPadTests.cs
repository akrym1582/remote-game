using System.Runtime.InteropServices;

// Run only in an isolated Linux environment without physical controllers.
public class VirtualPadTests
{
    [DllImport("SDL2")] static extern int SDL_JoystickAttachVirtual(int type, int axes, int buttons, int hats);
    [DllImport("SDL2")] static extern int SDL_JoystickDetachVirtual(int index);
    [DllImport("SDL2")] static extern nint SDL_JoystickOpen(int index);
    [DllImport("SDL2")] static extern void SDL_JoystickClose(nint stick);
    [DllImport("SDL2")] static extern int SDL_JoystickSetVirtualButton(nint stick, int button, byte value);
    [DllImport("SDL2")] static extern int SDL_JoystickSetVirtualAxis(nint stick, int axis, short value);
    [DllImport("SDL2")] static extern void SDL_JoystickUpdate();

    [Fact]
    public void VirtualSdlPressAndUnplug()
    {
        if (Environment.GetEnvironmentVariable("RG_TEST_SDL") != "1") return;
        NativeLibrary.SetDllImportResolver(typeof(Controller).Assembly,
            (name, _, _) => name == "SDL2" ? NativeLibrary.Load("libSDL2-2.0.so.0") : 0);
        using var controller = new Controller(false);
        int index = SDL_JoystickAttachVirtual(1, 6, 15, 1);
        Assert.Equal(0, index);
        var stick = SDL_JoystickOpen(index);
        Assert.NotEqual(0, stick);
        try
        {
            Assert.Equal(0, SDL_JoystickSetVirtualButton(stick, 0, 1));
            Assert.Equal(0, SDL_JoystickSetVirtualAxis(stick, 0, 12345));
            SDL_JoystickUpdate();
            var packet = controller.Poll(1000);
            Assert.NotNull(packet);
            var state = XboxReport.Decode(packet.AsSpan(12));
            Assert.Equal(4096, state.Buttons);
            Assert.Equal(12345, state.LX);
            Assert.Null(controller.Poll(1005));
        }
        finally
        {
            SDL_JoystickClose(stick);
            Assert.Equal(0, SDL_JoystickDetachVirtual(index));
        }
        SDL_JoystickUpdate();
        Assert.Equal(Broker.Neutral, controller.Poll(1010)![12..]);
    }
}

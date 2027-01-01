using System.Runtime.InteropServices;

static class Native
{
    const string SDL = "SDL2";
    public static void Load()
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64)
            throw new PlatformNotSupportedException("x64 required");
        NativeLibrary.SetDllImportResolver(typeof(Native).Assembly, (name, assembly, search) =>
        {
            if (name == "avcodec") return Codec;
            if (name == "avutil") return Util;
            if (name == SDL)
                return NativeLibrary.Load(OperatingSystem.IsWindows() ? "SDL2.dll" : "libSDL2-2.0.so.0", assembly, search);
            return 0;
        });

        // Load a matched FFmpeg pair. The AVFrame prefix used below is shared by 6, 7 and 8.
        foreach (int major in new[] { 62, 61, 60 })
        {
            string Library(string name, int version) => OperatingSystem.IsWindows()
                ? $"{name}-{version}.dll" : $"lib{name}.so.{version}";
            if (!NativeLibrary.TryLoad(Library("avcodec", major), typeof(Native).Assembly, null, out var codec))
                continue;
            var util = NativeLibrary.Load(Library("avutil", major - 2), typeof(Native).Assembly, null);
            Codec = codec;
            Util = util;
            return;
        }
        throw new DllNotFoundException("Install FFmpeg 6, 7 or 8 shared libraries.");
    }
    static nint Codec, Util;

    [DllImport("avcodec")] public static extern nint avcodec_find_decoder_by_name(string name);
    [DllImport("avcodec")] public static extern nint avcodec_alloc_context3(nint codec);
    [DllImport("avcodec")] public static extern int avcodec_open2(nint ctx, nint codec, nint options);
    [DllImport("avcodec")] public static extern void avcodec_free_context(ref nint ctx);
    [DllImport("avcodec")] public static extern nint av_packet_alloc();
    [DllImport("avcodec")] public static extern int av_new_packet(nint packet, int size);
    [DllImport("avcodec")] public static extern int av_packet_make_writable(nint packet);
    [DllImport("avcodec")] public static extern int av_grow_packet(nint packet, int extra);
    [DllImport("avcodec")] public static extern void av_shrink_packet(nint packet, int size);
    [DllImport("avcodec")] public static extern void av_packet_free(ref nint packet);
    [DllImport("avcodec")] public static extern int avcodec_send_packet(nint ctx, nint packet);
    [DllImport("avcodec")] public static extern int avcodec_receive_frame(nint ctx, nint frame);
    [DllImport("avutil")] public static extern nint av_frame_alloc();
    [DllImport("avutil")] public static extern void av_frame_move_ref(nint dst, nint src);
    [DllImport("avutil")] public static extern void av_frame_unref(nint frame);
    [DllImport("avutil")] public static extern void av_frame_free(ref nint frame);
    [DllImport("avutil")] public static extern int av_opt_set_int(nint obj, string name, long value, int flags);

    [StructLayout(LayoutKind.Explicit, Size = 56)]
    public struct Event
    {
        [FieldOffset(0)] public uint type;
        [FieldOffset(12)] public byte windowEvent;
        [FieldOffset(13)] public byte repeat;
        [FieldOffset(16)] public int scan;
        [FieldOffset(16)] public byte button;
        [FieldOffset(20)] public int x;
        [FieldOffset(24)] public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct AudioSpec
    {
        public int freq;
        public ushort format;
        public byte channels, silence;
        public ushort samples, padding;
        public uint size;
        public nint callback, userdata;
    }

    [DllImport(SDL)] public static extern int SDL_Init(uint flags);
    [DllImport(SDL)] public static extern void SDL_Quit();
    [DllImport(SDL)] public static extern nint SDL_CreateWindow(string title, int x, int y, int w, int h, uint flags);
    [DllImport(SDL)] public static extern void SDL_SetWindowTitle(nint window, string title);
    [DllImport(SDL)] public static extern int SDL_SetWindowFullscreen(nint window, uint flags);
    [DllImport(SDL)] public static extern void SDL_DestroyWindow(nint window);
    [DllImport(SDL)] public static extern int SDL_PollEvent(out Event ev);
    [DllImport(SDL)] public static extern nint SDL_CreateRenderer(nint window, int index, uint flags);
    [DllImport(SDL)] public static extern void SDL_DestroyRenderer(nint renderer);
    [DllImport(SDL)] public static extern int SDL_RenderSetLogicalSize(nint renderer, int w, int h);
    [DllImport(SDL)] public static extern nint SDL_CreateTexture(nint renderer, uint format, int access, int w, int h);
    [DllImport(SDL)] public static extern void SDL_DestroyTexture(nint texture);
    [DllImport(SDL)] public static extern int SDL_UpdateNVTexture(nint texture, nint rect, nint y, int yp, nint uv, int uvp);
    [DllImport(SDL)] public static extern int SDL_UpdateYUVTexture(nint texture, nint rect, nint y, int yp, nint u, int up, nint v, int vp);
    [DllImport(SDL)] public static extern int SDL_RenderClear(nint renderer);
    [DllImport(SDL)] public static extern int SDL_RenderCopy(nint renderer, nint texture, nint src, nint dest);
    [DllImport(SDL)] public static extern void SDL_RenderPresent(nint renderer);
    [DllImport(SDL)] public static extern uint SDL_OpenAudioDevice(nint device, int capture, ref AudioSpec desired, nint obtained, int changes);
    [DllImport(SDL)] public static extern void SDL_PauseAudioDevice(uint device, int pause);
    [DllImport(SDL)] public static extern uint SDL_GetQueuedAudioSize(uint device);
    [DllImport(SDL)] public static extern void SDL_ClearQueuedAudio(uint device);
    [DllImport(SDL)] public static extern int SDL_QueueAudio(uint device, short[] pcm, uint bytes);
    [DllImport(SDL)] public static extern void SDL_CloseAudioDevice(uint device);
}

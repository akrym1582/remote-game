using System.Runtime.InteropServices;
using static Native;
using Concentus;

sealed class Player(int width, int height, string codec, bool vsync) : IDisposable
{
    const string Idle = "Remote Game | Click to control | F11 full screen";
    nint direct, context, packet, frame, decoded, window, renderer, texture;
    uint audio;
    readonly short[] pcm = new short[1920];
    IOpusDecoder? opus;
    bool full, initialized;
    int packetSize;
    int textureFormat = -1, textureWidth, textureHeight;
    bool cuvid;
    public bool NeedKey { get; private set; }
    public string Backend { get; private set; } = "CPU";
    public double AudioQueueMs => audio == 0 ? 0 : SDL_GetQueuedAudioSize(audio) / 192d;
    readonly string decoder = codec switch { "H265" => "hevc", "AV1" => "av1", _ => "h264" };

    bool Open(string name)
    {
        var codec = avcodec_find_decoder_by_name(name);
        if (codec == 0) return false;
        context = avcodec_alloc_context3(codec);
        if (context == 0) throw new OutOfMemoryException();
        Check(av_opt_set_int(context, "threads", 1, 0));
        if (name.EndsWith("_cuvid", StringComparison.Ordinal)) av_opt_set_int(context, "delay", 0, 1);
        if (avcodec_open2(context, codec, 0) >= 0) return true;
        avcodec_free_context(ref context);
        return false;
    }

    public void Start(bool sound, bool gpu)
    {
        Load();
        Check(SDL_Init(sound ? 0x30u : 0x20u));
        initialized = true;
        window = SDL_CreateWindow(Idle, 0x2fff0000, 0x2fff0000, 1280, 720, 0x20);
        if (window == 0) throw new InvalidOperationException("SDL window");
        if (gpu) direct = TryDirect(window, width, height, codec, vsync);
        if (direct != 0)
        {
            Backend = OperatingSystem.IsWindows() ? "D3D11VA / D3D11" : "VAAPI / EGL";
            Console.Error.WriteLine($"{codec} {Backend}");
        }
        else StartSdl(gpu);
        if (!sound) return;
        var spec = new AudioSpec { freq = 48000, format = 0x8010, channels = 2, samples = 256 };
        audio = SDL_OpenAudioDevice(0, 0, ref spec, 0, 0);
        if (audio == 0) throw new InvalidOperationException("Audio device unavailable. Try --mute.");
        opus = OpusCodecFactory.CreateDecoder(48000, 2);
        SDL_PauseAudioDevice(audio, 0);
    }

    void StartSdl(bool gpu)
    {
        if (gpu && Open(decoder + "_cuvid"))
        {
            cuvid = true;
            Backend = "NVDEC / SDL2";
            Console.Error.WriteLine($"{codec} {Backend}");
        }
        else
        {
            if (gpu) Console.Error.WriteLine("GPU playback unavailable, using CPU.");
            if (!(decoder == "av1" && Open("libdav1d")) && !Open(decoder))
                throw new InvalidOperationException($"{codec} decoder unavailable");
            Backend = "CPU / SDL2";
        }
        if (packet == 0) packet = av_packet_alloc();
        if (frame == 0) frame = av_frame_alloc();
        if (decoded == 0) decoded = av_frame_alloc();
        if (decoded == 0 || context == 0 || packet == 0 || frame == 0) throw new OutOfMemoryException();
        if (renderer != 0) return;
        renderer = SDL_CreateRenderer(window, -1, vsync ? 4u : 0u);
        if (renderer == 0) throw new InvalidOperationException("SDL renderer");
        Check(SDL_RenderSetLogicalSize(renderer, width, height));
    }

    void Recover()
    {
        Console.Error.WriteLine("GPU video failed. Resuming on CPU at the next keyframe.");
        if (direct != 0) VideoClose(direct);
        direct = 0;
        cuvid = false;
        if (context != 0) avcodec_free_context(ref context);
        if (frame != 0) av_frame_unref(frame);
        if (decoded != 0) av_frame_unref(decoded);
        NeedKey = true;
        StartSdl(false);
    }

    public void LogicalPosition(ref Event e)
    {
        if (direct == 0) return; // SDL renderer has already normalized pointer positions.
        SDL_GetWindowSize(window, out int w, out int h);
        double ratio = Math.Min((double)w / width, (double)h / height);
        if (ratio <= 0) return;
        e.x = (int)((e.x - (w - width * ratio) / 2) / ratio);
        e.y = (int)((e.y - (h - height * ratio) / 2) / ratio);
    }

    static void Check(int code)
    {
        if (code < 0) throw new InvalidOperationException($"Media error {code}");
    }

    public void Audio(byte[] data, int length)
    {
        int samples = opus!.Decode(data.AsSpan(28, length), pcm, 960, false);
        if (SDL_GetQueuedAudioSize(audio) + samples * 4 > 4 * 1920) SDL_ClearQueuedAudio(audio);
        Check(SDL_QueueAudio(audio, pcm, checked((uint)samples * 4)));
    }

    public bool Decode(byte[] data, int length, bool key)
    {
        if (direct != 0)
        {
            int available = VideoPush(direct, ref data[28], length);
            if (available >= 0) return available == 1;
            Recover();
        }
        if (NeedKey && !key) return false;
        NeedKey = false;
        try { return DecodeSdl(data, length); }
        catch (InvalidOperationException) when (cuvid)
        {
            Recover();
            return false;
        }
    }

    bool DecodeSdl(byte[] data, int length)
    {
        // FFmpeg may retain a reference. Reuse storage only after making it writable.
        // grow/shrink preserve the zero padding required by the bitstream reader.
        if (packetSize == 0) Check(av_new_packet(packet, length));
        else
        {
            Check(av_packet_make_writable(packet));
            if (length > packetSize) Check(av_grow_packet(packet, length - packetSize));
            else if (length < packetSize) av_shrink_packet(packet, length);
        }
        packetSize = length;
        // AVPacket in FFmpeg 6–8 x64 starts with buf, pts, dts, data.
        Marshal.Copy(data, 28, Marshal.ReadIntPtr(packet, 24), length);
        int result = avcodec_send_packet(context, packet);
        Check(result);
        bool available = false;
        while ((result = avcodec_receive_frame(context, decoded)) >= 0)
        {
            // Keep the newest complete frame without copying its pixel planes.
            av_frame_unref(frame);
            av_frame_move_ref(frame, decoded);
            available = true;
        }
        if (result != -11) Check(result);
        return available;
    }

    public bool Present()
    {
        if (direct != 0)
        {
            if (VideoShow(direct) == 0) return true;
            Recover();
            return false;
        }
        if (NeedKey) return false;
        try { PresentSdl(); return true; }
        catch (Exception e) when (cuvid && (e is InvalidOperationException or InvalidDataException))
        {
            Recover();
            return false;
        }
    }

    void PresentSdl()
    {
        // AVFrame begins with data[8], linesize[8], extended_data, width, height, nb_samples, format.
        int Field(int offset) => Marshal.ReadInt32(frame, offset);
        nint Plane(int index) => Marshal.ReadIntPtr(frame, 8 * index);
        int format = Field(116); // AV_PIX_FMT_YUV420P or AV_PIX_FMT_NV12
        int w = Field(104), h = Field(108);
        if (h is not (540 or 720 or 1080) || h > height || w != h * 16 / 9 || format is not (0 or 23))
            throw new InvalidDataException("Expected YUV420P or NV12 at negotiated size");
        if (textureFormat != format || w != textureWidth || h != textureHeight)
        {
            if (texture != 0) SDL_DestroyTexture(texture);
            texture = SDL_CreateTexture(renderer, format == 0 ? 0x56555949u : 0x3231564eu, 1, w, h);
            if (texture == 0) throw new InvalidOperationException("SDL video texture");
            textureFormat = format;
            textureWidth = w; textureHeight = h;
        }
        if (format == 23)
            Check(SDL_UpdateNVTexture(texture, 0, Plane(0), Field(64), Plane(1), Field(68)));
        else
            Check(SDL_UpdateYUVTexture(texture, 0, Plane(0), Field(64), Plane(1), Field(68), Plane(2), Field(72)));
        Check(SDL_RenderClear(renderer));
        Check(SDL_RenderCopy(renderer, texture, 0, 0));
        SDL_RenderPresent(renderer);
        av_frame_unref(frame);
    }

    public void SetArmed(bool value) => SDL_SetWindowTitle(window, value ? "Remote Game | Esc to release" : Idle);
    public void ToggleFull()
    {
        full = !full;
        Check(SDL_SetWindowFullscreen(window, full ? 0x1001u : 0u));
    }

    public void Dispose()
    {
        if (direct != 0) VideoClose(direct);
        if (audio != 0) SDL_CloseAudioDevice(audio);
        opus?.Dispose();
        if (texture != 0) SDL_DestroyTexture(texture);
        if (renderer != 0) SDL_DestroyRenderer(renderer);
        if (window != 0) SDL_DestroyWindow(window);
        if (initialized) SDL_Quit();
        if (packet != 0) av_packet_free(ref packet);
        if (decoded != 0) av_frame_free(ref decoded);
        if (frame != 0) av_frame_free(ref frame);
        if (context != 0) avcodec_free_context(ref context);
    }
}

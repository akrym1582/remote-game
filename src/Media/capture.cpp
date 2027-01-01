#define NOMINMAX
#include "layout.h"
#include <array>
#include <chrono>
#include <d3d11.h>
#include <dxgi1_2.h>
#include <thread>
#include <memory>
#include <string>
#include <windows.h>
#include <wrl/client.h>
extern "C" {
#include <libavcodec/avcodec.h>
#include <libavfilter/avfilter.h>
#include <libavfilter/buffersink.h>
#include <libavutil/hwcontext_d3d11va.h>
#include <libavutil/opt.h>
}
using Microsoft::WRL::ComPtr;
static void check(int hr) {
  if (hr < 0)
    throw hr;
}
struct Session {
  AVFilterGraph *graph = avfilter_graph_alloc();
  AVFilterContext *sink = nullptr;
  AVFrame *src = av_frame_alloc(), *dst = av_frame_alloc();
  AVPacket *packet = av_packet_alloc();
  AVCodecContext *encoder = nullptr;
  AVBufferRef *pool = nullptr;
  ComPtr<ID3D11VideoDevice> video;
  ComPtr<ID3D11VideoContext> ctx;
  ComPtr<ID3D11VideoProcessorEnumerator> modes;
  ComPtr<ID3D11VideoProcessor> vp;
  // A view retains its texture. Only reuse views of the exact pool surface
  // and array slice. Keep the cache bounded across long desktop sessions.
  struct View {
    ID3D11Texture2D *texture = nullptr;
    UINT slice = 0;
    ComPtr<ID3D11VideoProcessorInputView> input;
    ComPtr<ID3D11VideoProcessorOutputView> output;
  };
  std::array<View, 3> inputs{}, outputs{};
  size_t nextIn = 0, nextOut = 0;
  double grabMs = 0, encodeMs = 0;
  int codec, h, fps, rate;
  int64_t seq = 0;
  bool amd;
  ComPtr<IDXGIOutputDuplication> duplication;
  ComPtr<ID3D11Texture2D> desktop;
  ComPtr<ID3D11DeviceContext> copyContext;
  std::chrono::steady_clock::time_point previous{};
  int advance = 0;
  bool tightVBV = false;
  static bool enabled(const wchar_t *name) {
    wchar_t value[2]{};
    return GetEnvironmentVariableW(name, value, 2) == 1 && value[0] == L'1';
  }
  wchar_t info[256]{};
  ~Session() {
    avcodec_free_context(&encoder);
    av_frame_free(&src);
    av_frame_free(&dst);
    av_buffer_unref(&pool);
    av_packet_free(&packet);
    avfilter_graph_free(&graph);
  }
  void init(int c, int height, int f, int mbps, int screen) {
    codec = c;
    h = height;
    fps = f;
    if (!graph || !src || !dst || !packet)
      throw -1;
    AVFilterContext *grab = nullptr;
    std::string args =
        "draw_mouse=1:dup_frames=1:output_idx=" + std::to_string(screen) +
        ":framerate=" + std::to_string(fps);
    auto filter = avfilter_get_by_name("ddagrab");
    if (!filter)
      throw -1;
    check(avfilter_graph_create_filter(&grab, filter, "desktop", args.c_str(),
                                       nullptr, graph));
    check(avfilter_graph_create_filter(&sink,
                                       avfilter_get_by_name("buffersink"),
                                       "output", nullptr, nullptr, graph));
    check(avfilter_link(grab, 0, sink, 0));
    check(avfilter_graph_config(graph, nullptr));
    check(av_buffersink_get_frame(sink, src));
    if (src->format != AV_PIX_FMT_D3D11 || !src->hw_frames_ctx)
      throw -1;
    auto frames = (AVHWFramesContext *)src->hw_frames_ctx->data;
    auto hw = (AVD3D11VADeviceContext *)frames->device_ctx->hwctx;
    ComPtr<IDXGIDevice> dev;
    check(hw->device->QueryInterface(IID_PPV_ARGS(&dev)));
    ComPtr<IDXGIAdapter> adapter;
    check(dev->GetAdapter(&adapter));
    DXGI_ADAPTER_DESC desc{};
    check(adapter->GetDesc(&desc));
    amd = desc.VendorId == 0x1002;
    swprintf(info, 256, L"%ls / %ls / LUID %08x:%08x / D3D %x",
             desc.Description, amd ? L"AMF" : L"NVENC",
             (unsigned)desc.AdapterLuid.HighPart,
             (unsigned)desc.AdapterLuid.LowPart,
             (unsigned)hw->device->GetFeatureLevel());
    if (!amd && desc.VendorId != 0x10de)
      throw -1;
    check(hw->device->QueryInterface(IID_PPV_ARGS(&video)));
    check(hw->device_context->QueryInterface(IID_PPV_ARGS(&ctx)));
    D3D11_VIDEO_PROCESSOR_CONTENT_DESC d{};
    d.InputFrameFormat = D3D11_VIDEO_FRAME_FORMAT_PROGRESSIVE;
    d.InputWidth = src->width;
    d.InputHeight = src->height;
    d.OutputWidth = width(h);
    d.OutputHeight = h;
    d.InputFrameRate = d.OutputFrameRate = {(UINT)fps, 1};
    check(video->CreateVideoProcessorEnumerator(&d, &modes));
    check(video->CreateVideoProcessor(modes.Get(), 0, &vp));
    ctx->VideoProcessorSetStreamFrameFormat(vp.Get(), 0, D3D11_VIDEO_FRAME_FORMAT_PROGRESSIVE);
    ctx->VideoProcessorSetStreamAutoProcessingMode(vp.Get(), 0, FALSE);
    D3D11_VIDEO_PROCESSOR_COLOR_SPACE rgb{}, yuv{};
    rgb.Nominal_Range = 2;
    yuv.YCbCr_Matrix = 1;
    yuv.Nominal_Range = 1;
    ctx->VideoProcessorSetStreamColorSpace(vp.Get(), 0, &rgb);
    ctx->VideoProcessorSetOutputColorSpace(vp.Get(), &yuv);
    pool = av_hwframe_ctx_alloc(frames->device_ref);
    if (!pool)
      throw -1;
    auto out = (AVHWFramesContext *)pool->data;
    out->format = AV_PIX_FMT_D3D11;
    out->sw_format = AV_PIX_FMT_NV12;
    out->width = width(h);
    out->height = h;
    ((AVD3D11VAFramesContext *)out->hwctx)->BindFlags =
        D3D11_BIND_RENDER_TARGET;
    check(av_hwframe_ctx_init(pool));
    tightVBV = enabled(L"RG_ONE_FRAME_VBV");
    configure(mbps);
    // Use the same display and FFmpeg hardware device as the probe. The
    // frame pool keeps the device alive after releasing the filter graph.
    if (enabled(L"RG_DXGI_DIRECT")) {
      ComPtr<IDXGIOutput> output;
      ComPtr<IDXGIOutput1> output1;
      check(adapter->EnumOutputs(screen, &output));
      check(output.As(&output1));
      D3D11_TEXTURE2D_DESC desc{};
      desc.Width = src->width;
      desc.Height = src->height;
      desc.MipLevels = desc.ArraySize = desc.SampleDesc.Count = 1;
      desc.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
      desc.BindFlags = D3D11_BIND_SHADER_RESOURCE;
      check(hw->device->CreateTexture2D(&desc, nullptr, &desktop));
      copyContext = hw->device_context;
      av_frame_unref(src);
      avfilter_graph_free(&graph);
      sink = nullptr;
      check(output1->DuplicateOutput(hw->device, &duplication));
      DXGI_OUTDUPL_DESC mode{};
      duplication->GetDesc(&mode);
      if (mode.Rotation != DXGI_MODE_ROTATION_IDENTITY ||
          mode.ModeDesc.Width != desc.Width || mode.ModeDesc.Height != desc.Height)
        throw -1;
    }
    av_frame_unref(src); // discard the probe, which predates encoder startup
  }
  void configure(int mbps) {
    avcodec_free_context(&encoder);
    std::string name = codec == 0 ? "av1" : codec == 1 ? "hevc" : "h264";
    name += amd ? "_amf" : "_nvenc";
    auto impl = avcodec_find_encoder_by_name(name.c_str());
    if (!impl)
      throw -1;
    auto e = encoder = avcodec_alloc_context3(impl);
    if (!e)
      throw -1;
    e->width = width(h);
    e->height = h;
    e->pix_fmt = AV_PIX_FMT_D3D11;
    e->hw_frames_ctx = av_buffer_ref(pool);
    if (!e->hw_frames_ctx)
      throw -1;
    e->time_base = {1, fps};
    e->framerate = {fps, 1};
    e->gop_size = fps;
    e->max_b_frames = 0;
    e->bit_rate = e->rc_max_rate = mbps * 1000000;
    e->rc_buffer_size = (tightVBV ? 1 : 2) * e->bit_rate / fps;
    e->colorspace = AVCOL_SPC_BT709;
    e->color_primaries = AVCOL_PRI_BT709;
    e->color_trc = AVCOL_TRC_BT709;
    e->color_range = AVCOL_RANGE_MPEG;
    auto option = [e](const char *key, const char *val) {
      check(av_opt_set(e->priv_data, key, val, 0));
    };
    option("rc", "cbr");
    option(amd ? "forced_idr" : "forced-idr", "1");
    if (amd && codec != 2)
      option("header_insertion_mode", codec == 0 ? "frame" : "idr");
    if (amd && codec == 2)
      option("bf", "0");
    if (codec == 2)
      option("profile", amd ? "constrained_baseline" : "baseline");
    if (amd) {
      option("usage", "ultralowlatency");
      option("quality", "speed");
      option("async_depth", "1");
      option("preanalysis", "0");
    } else {
      option("preset", "p2");
      option("tune", "ull");
      option("zerolatency", "1");
      option("delay", "0");
      option("rc-lookahead", "0");
    }
    check(avcodec_open2(e, impl, nullptr));
    rate = mbps;
  }
  int read(uint8_t *buf, int cap, int force, int mbps, int *key) {
    bool interactive = force == 2;
    force &= 1;
    HDESK desk = OpenInputDesktop(0, FALSE, DESKTOP_READOBJECTS);
    if (!desk)
      throw -1;
    wchar_t name[256]{};
    DWORD count;
    auto ok =
        GetUserObjectInformationW(desk, UOI_NAME, name, sizeof name, &count);
    CloseDesktop(desk);
    if (!ok || _wcsicmp(name, L"Default"))
      throw -1;
    if (mbps != rate) {
      configure(mbps);
      force = 1;
    }
    using Clock = std::chrono::steady_clock;
    auto start = Clock::now();
    grabMs = encodeMs = 0;
    if (duplication) {
      if (previous != Clock::time_point{}) {
        int period = 1000000 / fps;
        int next = interactive && fps <= 60 ? period / 4 : 0;
        period += advance - next;
        advance = next;
        std::this_thread::sleep_until(previous + std::chrono::microseconds(period));
      }
      DXGI_OUTDUPL_FRAME_INFO frame{};
      ComPtr<IDXGIResource> resource;
      HRESULT hr = duplication->AcquireNextFrame(16, &frame, &resource);
      if (hr == DXGI_ERROR_WAIT_TIMEOUT) {
        if (previous == Clock::time_point{} ||
            (!force && Clock::now() - previous < std::chrono::milliseconds(100)))
          return 0;
      } else {
        check(hr);
        // Never keep a duplication surface past ReleaseFrame. The reusable
        // GPU copy also supports forced IDRs on an unchanged desktop.
        ComPtr<ID3D11Texture2D> tex;
        HRESULT query = resource.As(&tex);
        if (SUCCEEDED(query)) copyContext->CopyResource(desktop.Get(), tex.Get());
        check(duplication->ReleaseFrame());
        check(query);
      }
      previous = Clock::now();
    } else {
      int result = av_buffersink_get_frame(sink, src);
      if (result == AVERROR(EAGAIN)) return 0;
      check(result);
    }
    auto captured = Clock::now();
    grabMs = std::chrono::duration<double, std::milli>(captured - start).count();
    av_frame_unref(dst);
    check(av_hwframe_get_buffer(pool, dst, 0));
    auto input = desktop ? desktop.Get() : (ID3D11Texture2D *)src->data[0];
    auto output = (ID3D11Texture2D *)dst->data[0];
    auto slice = (UINT)(uintptr_t)src->data[1];
    ID3D11VideoProcessorInputView *iv = nullptr;
    ID3D11VideoProcessorOutputView *ov = nullptr;
    for (auto &v : inputs)
      if (v.texture == input && v.slice == slice)
        iv = v.input.Get();
    if (!iv) {
      auto &v = inputs[nextIn++ % inputs.size()];
      D3D11_VIDEO_PROCESSOR_INPUT_VIEW_DESC in{};
      in.ViewDimension = D3D11_VPIV_DIMENSION_TEXTURE2D;
      in.Texture2D.ArraySlice = slice;
      check(video->CreateVideoProcessorInputView(
          input, modes.Get(), &in, v.input.ReleaseAndGetAddressOf()));
      v.texture = input;
      v.slice = slice;
      iv = v.input.Get();
    }
    for (auto &v : outputs)
      if (v.texture == output)
        ov = v.output.Get();
    if (!ov) {
      auto &v = outputs[nextOut++ % outputs.size()];
      D3D11_VIDEO_PROCESSOR_OUTPUT_VIEW_DESC out{};
      out.ViewDimension = D3D11_VPOV_DIMENSION_TEXTURE2D;
      check(video->CreateVideoProcessorOutputView(
          output, modes.Get(), &out, v.output.ReleaseAndGetAddressOf()));
      v.texture = output;
      ov = v.output.Get();
    }
    D3D11_VIDEO_PROCESSOR_STREAM stream{};
    stream.Enable = TRUE;
    stream.pInputSurface = iv;
    check(ctx->VideoProcessorBlt(vp.Get(), ov, 0, 1, &stream));
    av_frame_unref(src);
    dst->pts = seq++;
    dst->pict_type = force ? AV_PICTURE_TYPE_I : AV_PICTURE_TYPE_NONE;
    check(avcodec_send_frame(encoder, dst));
    av_packet_unref(packet);
    int r = avcodec_receive_packet(encoder, packet);
    encodeMs = std::chrono::duration<double, std::milli>(Clock::now() - captured).count();
    if (r == AVERROR(EAGAIN))
      return 0;
    check(r);
    if (packet->size > cap)
      throw -1;
    memcpy(buf, packet->data, packet->size);
    *key = packet->flags & AV_PKT_FLAG_KEY;
    return packet->size;
  }
};
#define API extern "C" __declspec(dllexport)
API int CheckFfmpeg() {
  return avfilter_get_by_name("ddagrab") &&
         avcodec_find_encoder_by_name("h264_nvenc") &&
         avcodec_find_encoder_by_name("h264_amf");
}
API Session *Open(int c, int h, int f, int rate, int screen) {
  try {
    auto s = std::make_unique<Session>();
    s->init(c, h, f, rate, screen);
    return s.release();
  } catch (...) {
    return nullptr;
  }
}
API int Read(Session *s, uint8_t *data, int cap, int force, int rate,
             int *key) {
  try {
    return s->read(data, cap, force, rate, key);
  } catch (...) {
    return -1;
  }
}
API void Timing(Session *s, double *grab, double *encode) {
  *grab = s->grabMs;
  *encode = s->encodeMs;
}
API const wchar_t *Description(Session *s) { return s->info; }
API void Close(Session *s) { delete s; }

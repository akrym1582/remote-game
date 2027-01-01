#pragma once
#include <array>
#include <d3d11.h>
#include <dxgi1_5.h>
#include <wrl/client.h>
extern "C" {
#include <libavutil/hwcontext_d3d11va.h>
}

using Microsoft::WRL::ComPtr;
struct Presenter {
  static constexpr auto type = AV_HWDEVICE_TYPE_D3D11VA;
  static constexpr auto format = AV_PIX_FMT_D3D11;
  HWND window{};
  bool vsync{}, tearing{};
  ComPtr<ID3D11VideoDevice> device;
  ComPtr<ID3D11VideoContext> context;
  ComPtr<IDXGISwapChain1> swap;
  ComPtr<ID3D11VideoProcessorEnumerator> modes;
  ComPtr<ID3D11VideoProcessor> processor;
  ComPtr<ID3D11VideoProcessorOutputView> output;
  struct View {
    ID3D11Texture2D *surface{};
    UINT slice{};
    ComPtr<ID3D11VideoProcessorInputView> view;
  };
  std::array<View, 16> inputs{};
  size_t next{};
  UINT w{}, h{}, srcW{}, srcH{};

  void open(AVHWDeviceContext *hw, void *, uintptr_t handle, bool sync) {
    window = reinterpret_cast<HWND>(handle);
    vsync = sync;
    auto d = static_cast<AVD3D11VADeviceContext *>(hw->hwctx);
    require(SUCCEEDED(d->device->QueryInterface(IID_PPV_ARGS(&device))));
    require(SUCCEEDED(d->device_context->QueryInterface(IID_PPV_ARGS(&context))));
    ComPtr<IDXGIDevice1> dxgi;
    ComPtr<IDXGIAdapter> adapter;
    ComPtr<IDXGIFactory2> factory;
    require(SUCCEEDED(d->device->QueryInterface(IID_PPV_ARGS(&dxgi))));
    require(SUCCEEDED(dxgi->GetAdapter(&adapter)));
    require(SUCCEEDED(adapter->GetParent(IID_PPV_ARGS(&factory))));
    require(SUCCEEDED(dxgi->SetMaximumFrameLatency(1)));
    DXGI_SWAP_CHAIN_DESC1 desc{};
    desc.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
    desc.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
    desc.SampleDesc.Count = 1;
    desc.BufferCount = 2;
    wchar_t flag[2]{};
    ComPtr<IDXGIFactory5> modern;
    BOOL supported = FALSE;
    tearing = !sync && GetEnvironmentVariableW(L"RG_ALLOW_TEARING", flag, 2) == 1 &&
        flag[0] == L'1' && SUCCEEDED(factory.As(&modern)) &&
        SUCCEEDED(modern->CheckFeatureSupport(DXGI_FEATURE_PRESENT_ALLOW_TEARING,
            &supported, sizeof(supported))) && supported;
    if (tearing) desc.Flags = DXGI_SWAP_CHAIN_FLAG_ALLOW_TEARING;
    desc.SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD;
    require(SUCCEEDED(factory->CreateSwapChainForHwnd(
        d->device, window, &desc, nullptr, nullptr, &swap)));
    factory->MakeWindowAssociation(window, DXGI_MWA_NO_ALT_ENTER);
  }
  void close() {
    inputs = {};
    output.Reset();
    processor.Reset();
    modes.Reset();
    swap.Reset();
    context.Reset();
    device.Reset();
  }
  void resize(UINT width, UINT height, UINT sw, UINT sh) {
    inputs = {};
    output.Reset();
    if (width != w || height != h)
      require(SUCCEEDED(swap->ResizeBuffers(0, width, height, DXGI_FORMAT_UNKNOWN, tearing ? DXGI_SWAP_CHAIN_FLAG_ALLOW_TEARING : 0)));
    w = width;
    h = height;
    srcW = sw;
    srcH = sh;
    D3D11_VIDEO_PROCESSOR_CONTENT_DESC desc{};
    desc.InputFrameFormat = D3D11_VIDEO_FRAME_FORMAT_PROGRESSIVE;
    desc.InputWidth = sw;
    desc.InputHeight = sh;
    desc.OutputWidth = w;
    desc.OutputHeight = h;
    desc.InputFrameRate = desc.OutputFrameRate = {60, 1};
    desc.Usage = D3D11_VIDEO_USAGE_PLAYBACK_NORMAL;
    require(SUCCEEDED(device->CreateVideoProcessorEnumerator(
        &desc, modes.ReleaseAndGetAddressOf())));
    require(SUCCEEDED(device->CreateVideoProcessor(
        modes.Get(), 0, processor.ReleaseAndGetAddressOf())));
    ComPtr<ID3D11Texture2D> back;
    require(SUCCEEDED(swap->GetBuffer(0, IID_PPV_ARGS(&back))));
    D3D11_VIDEO_PROCESSOR_OUTPUT_VIEW_DESC out{};
    out.ViewDimension = D3D11_VPOV_DIMENSION_TEXTURE2D;
    require(SUCCEEDED(device->CreateVideoProcessorOutputView(
        back.Get(), modes.Get(), &out, &output)));
    auto vp = processor.Get();
    context->VideoProcessorSetStreamFrameFormat(
        vp, 0, D3D11_VIDEO_FRAME_FORMAT_PROGRESSIVE);
    context->VideoProcessorSetStreamAutoProcessingMode(vp, 0, FALSE);
    D3D11_VIDEO_PROCESSOR_COLOR_SPACE yuv{}, rgb{};
    yuv.YCbCr_Matrix = 1;
    yuv.Nominal_Range = 1;
    rgb.Nominal_Range = 2;
    context->VideoProcessorSetStreamColorSpace(vp, 0, &yuv);
    context->VideoProcessorSetOutputColorSpace(vp, &rgb);
    D3D11_VIDEO_COLOR black{};
    black.RGBA.A = 1;
    context->VideoProcessorSetOutputBackgroundColor(vp, FALSE, &black);
    RECT src{0, 0, LONG(sw), LONG(sh)};
    LONG dx = w * sh > h * sw ? (w - h * sw / sh) / 2 : 0;
    LONG dy = h * sw > w * sh ? (h - w * sh / sw) / 2 : 0;
    RECT dest{dx, dy, LONG(w) - dx, LONG(h) - dy};
    context->VideoProcessorSetStreamSourceRect(vp, 0, TRUE, &src);
    context->VideoProcessorSetStreamDestRect(vp, 0, TRUE, &dest);
  }
  void draw(AVFrame *frame) {
    RECT rect;
    require(GetClientRect(window, &rect));
    if (rect.right <= 0 || rect.bottom <= 0) return;
    if (UINT(rect.right) != w || UINT(rect.bottom) != h ||
        UINT(frame->width) != srcW || UINT(frame->height) != srcH)
      resize(rect.right, rect.bottom, frame->width, frame->height);
    auto texture = reinterpret_cast<ID3D11Texture2D *>(frame->data[0]);
    UINT slice = UINT(uintptr_t(frame->data[1]));
    ID3D11VideoProcessorInputView *input = nullptr;
    for (auto &entry : inputs)
      if (entry.surface == texture && entry.slice == slice)
        input = entry.view.Get();
    if (!input) {
      D3D11_VIDEO_PROCESSOR_INPUT_VIEW_DESC in{};
      in.ViewDimension = D3D11_VPIV_DIMENSION_TEXTURE2D;
      in.Texture2D.ArraySlice = slice;
      auto &entry = inputs[next++ % inputs.size()];
      require(SUCCEEDED(device->CreateVideoProcessorInputView(
          texture, modes.Get(), &in, entry.view.ReleaseAndGetAddressOf())));
      entry.surface = texture;
      entry.slice = slice;
      input = entry.view.Get();
    }
    D3D11_VIDEO_PROCESSOR_STREAM stream{};
    stream.Enable = TRUE;
    stream.pInputSurface = input;
    require(SUCCEEDED(context->VideoProcessorBlt(
        processor.Get(), output.Get(), 0, 1, &stream)));
    require(SUCCEEDED(swap->Present(vsync ? 1 : 0, tearing ? DXGI_PRESENT_ALLOW_TEARING : 0)));
  }
};

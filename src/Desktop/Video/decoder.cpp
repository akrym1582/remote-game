// Low-delay FFmpeg hardware decode. An unavailable device/format is a normal
// initialization failure. The managed client owns fallback and keyframe requests.
#define NOMINMAX
#include <cstdint>
#include <cstring>
#include <memory>
extern "C" {
#include <libavcodec/avcodec.h>
#include <libavutil/hwcontext.h>
}
static void require(bool ok) {
  if (!ok) throw 1;
}
#ifdef _WIN32
#include "d3d.h"
#define EXPORT extern "C" __declspec(dllexport)
#else
#include "egl.h"
#define EXPORT extern "C" __attribute__((visibility("default")))
#endif

struct Player {
  AVBufferRef *device = nullptr;
  AVCodecContext *codec = nullptr;
  AVPacket *packet = av_packet_alloc();
  AVFrame *frame = av_frame_alloc(), *latest = av_frame_alloc();
  Presenter presenter;
  int width{}, height{};

  ~Player() {
    presenter.close();
    av_frame_free(&latest);
    av_frame_free(&frame);
    av_packet_free(&packet);
    avcodec_free_context(&codec);
    av_buffer_unref(&device);
  }

  void open(void *display, uintptr_t window, int w, int h, int kind, bool sync) {
    require(frame && latest && packet && window && w > 0 && h > 0);
    width = w;
    height = h;
    const AVCodec *decoder = avcodec_find_decoder_by_name(
        kind == 0 ? "av1" : kind == 1 ? "hevc" : "h264");
    require(decoder != nullptr);
    bool available = false;
    for (int i = 0; auto config = avcodec_get_hw_config(decoder, i); i++) {
      if (config->device_type == Presenter::type &&
          config->pix_fmt == Presenter::format &&
          (config->methods & AV_CODEC_HW_CONFIG_METHOD_HW_DEVICE_CTX)) {
        available = true;
        break;
      }
    }
    require(available);
    require(av_hwdevice_ctx_create(&device, Presenter::type, nullptr, nullptr, 0) >= 0);
    codec = avcodec_alloc_context3(decoder);
    require(codec);
    codec->hw_device_ctx = av_buffer_ref(device);
    require(codec->hw_device_ctx);
    codec->get_format = [](AVCodecContext *, const AVPixelFormat *formats) {
      for (; *formats != AV_PIX_FMT_NONE; formats++)
        if (*formats == Presenter::format) return *formats;
      return AV_PIX_FMT_NONE;
    };
    codec->thread_count = 1;
    codec->flags |= AV_CODEC_FLAG_LOW_DELAY;
    codec->max_pixels = 1920 * 1152;
    require(avcodec_open2(codec, decoder, nullptr) >= 0);
    presenter.open(reinterpret_cast<AVHWDeviceContext *>(device->data), display, window, sync);
  }

  int decode(const uint8_t *data, int size) {
    require(data && size > 0 && size <= 4194304);
    if (!packet->buf)
      require(av_new_packet(packet, size) >= 0);
    else {
      require(av_packet_make_writable(packet) >= 0);
      if (size > packet->size)
        require(av_grow_packet(packet, size - packet->size) >= 0);
      else if (size < packet->size)
        av_shrink_packet(packet, size);
    }
    memcpy(packet->data, data, size);
    require(avcodec_send_packet(codec, packet) >= 0);
    int result, ready = 0;
    while ((result = avcodec_receive_frame(codec, frame)) >= 0) {
      require((frame->height == 540 || frame->height == 720 || frame->height == 1080) &&
              frame->width == frame->height * 16 / 9 && frame->width <= width &&
              frame->height <= height && frame->format == Presenter::format);
      av_frame_unref(latest);
      av_frame_move_ref(latest, frame);
      ready = 1;
    }
    require(result == AVERROR(EAGAIN));
    return ready;
  }
};

EXPORT Player *VideoOpen(void *display, uintptr_t window, int w, int h, int kind, int sync) {
  try {
    auto player = std::make_unique<Player>();
    player->open(display, window, w, h, kind, sync != 0);
    return player.release();
  } catch (...) { return nullptr; }
}

EXPORT int VideoPush(Player *player, const uint8_t *data, int size) {
  try { return player->decode(data, size); }
  catch (...) { return -1; }
}

EXPORT int VideoShow(Player *player) {
  try {
    player->presenter.draw(player->latest);
    av_frame_unref(player->latest);
    return 0;
  } catch (...) { return -1; }
}
EXPORT void VideoClose(Player *player) { delete player; }

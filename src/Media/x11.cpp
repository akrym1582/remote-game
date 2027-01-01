// Optional X11 software capture. Only compressed pictures leave this process.
// The host requests one picture at a time so backpressure never queues grabs.
#include "layout.h"
#include "bgra709.h"
#include <algorithm>
#include <chrono>
#include <cstdint>
#include <cstdio>
#include <memory>
#include <poll.h>
#include <sys/ipc.h>
#include <sys/shm.h>
#include <thread>
extern "C" {
#include <libavcodec/avcodec.h>
#include <libavutil/opt.h>
#include <libswscale/swscale.h>
}
#include <X11/Xlib.h>
#include <X11/Xutil.h>
#include <X11/extensions/XShm.h>
#include <X11/extensions/Xdamage.h>
#include <X11/extensions/Xfixes.h>

using namespace std::chrono;
using Clock = steady_clock;
static void require(bool success) {
  if (!success)
    throw 1;
}
static uint32_t micros(Clock::duration duration) {
  return static_cast<uint32_t>(duration_cast<microseconds>(duration).count());
}

struct Grab {
  Display *display = XOpenDisplay(nullptr);
  Window root{};
  XShmSegmentInfo segment{};
  XImage *image = nullptr;
  Damage changes{};
  int damageEvent{}, cursorEvent{}, mouseX = -1, mouseY = -1;
  Clock::time_point last{};
  microseconds advance{};
  ~Grab() {
    if (image) {
      image->data = nullptr;
      XDestroyImage(image);
    }
    if (display)
      XCloseDisplay(display);
    if (segment.shmaddr && segment.shmaddr != reinterpret_cast<char *>(-1))
      shmdt(segment.shmaddr);
  }

  void open() {
    int error;
    require(display && XShmQueryExtension(display) &&
            XDamageQueryExtension(display, &damageEvent, &error) &&
            XFixesQueryExtension(display, &cursorEvent, &error));
    int screen = DefaultScreen(display);
    root = RootWindow(display, screen);
    int w = DisplayWidth(display, screen), h = DisplayHeight(display, screen);
    require(w > 0 && h > 0 && w <= 8192 && h <= 8192);
    image = XShmCreateImage(display, DefaultVisual(display, screen),
                            DefaultDepth(display, screen), ZPixmap, nullptr,
                            &segment, w, h);
    require(image && image->bits_per_pixel == 32 && image->red_mask == 0xff0000 &&
            image->green_mask == 0xff00 && image->blue_mask == 0xff &&
            image->byte_order == LSBFirst);
    segment.shmid = shmget(IPC_PRIVATE, size_t(image->bytes_per_line) * h,
                           IPC_CREAT | 0600);
    require(segment.shmid >= 0);
    image->data = segment.shmaddr = static_cast<char *>(shmat(segment.shmid, nullptr, 0));
    // Linux permits attaching a marked segment until the last user detaches.
    shmctl(segment.shmid, IPC_RMID, nullptr);
    require(image->data != reinterpret_cast<char *>(-1));
    segment.readOnly = False;
    require(XShmAttach(display, &segment));
    changes = XDamageCreate(display, root, XDamageReportNonEmpty);
    XFixesSelectCursorInput(display, root, XFixesDisplayCursorNotifyMask);
    XSync(display, False);
  }

  void pace(int fps, bool idle, bool interactive) {
    if (last == Clock::time_point{}) return;
    auto period = microseconds(1000000 / fps);
    // Borrow at most a quarter period. Repay it when input subsides.
    auto next = interactive && fps <= 60 ? period / 4 : microseconds{};
    period += advance - next;
    advance = next;
    std::this_thread::sleep_until(last + period);
    if (!idle) return;
    // XDamage wakes on the next redraw. Pointer motion may leave pixels clean.
    auto keepAlive = last + milliseconds(100);
    while (Clock::now() < keepAlive && !XPending(display)) {
      Window a, b;
      int x, y, wx, wy;
      unsigned mask;
      if (!XQueryPointer(display, root, &a, &b, &x, &y, &wx, &wy, &mask) ||
          x != mouseX || y != mouseY || XPending(display))
        break;
      pollfd fd{ConnectionNumber(display), POLLIN, 0};
      if (poll(&fd, 1, (1000 + fps - 1) / fps) != 0) break;
    }
  }

  void read() {
    last = Clock::now();
    XEvent e;
    while (XPending(display)) XNextEvent(display, &e);
    XDamageSubtract(display, changes, None, None);
    require(XShmGetImage(display, root, image, 0, 0, AllPlanes));
    std::unique_ptr<XFixesCursorImage, decltype(&XFree)> cursor(
        XFixesGetCursorImage(display), XFree);
    if (!cursor) return;
    mouseX = cursor->x;
    mouseY = cursor->y;
    int left = mouseX - cursor->xhot, top = mouseY - cursor->yhot;
    for (int y = std::max(0, top); y < std::min(image->height, top + cursor->height); y++) {
      auto row = reinterpret_cast<uint8_t *>(image->data + y * image->bytes_per_line);
      for (int x = std::max(0, left); x < std::min(image->width, left + cursor->width); x++) {
        uint32_t pixel = cursor->pixels[(y - top) * cursor->width + x - left];
        unsigned inverse = 255 - (pixel >> 24);
        // XFixes supplies premultiplied ARGB.
        for (int i = 0; i < 3; i++) {
          auto &dst = row[4 * x + i];
          dst = ((pixel >> (8 * i)) & 255) + (dst * inverse + 127) / 255;
        }
      }
    }
  }
};

struct Encoder {
  AVCodecContext *ctx = nullptr;
  AVFrame *frame = av_frame_alloc();
  AVPacket *packet = av_packet_alloc();
  SwsContext *scale = nullptr;
  int64_t pts = 0;
  ~Encoder() {
    av_packet_free(&packet);
    av_frame_free(&frame);
    avcodec_free_context(&ctx);
    sws_freeContext(scale);
  }

  void open(const XImage &src, int height, int fps, int rate) {
    auto codec = avcodec_find_encoder_by_name("libx264");
    require(codec && frame && packet);
    ctx = avcodec_alloc_context3(codec);
    require(ctx);
    ctx->width = frame->width = width(height);
    ctx->height = frame->height = height;
    ctx->pix_fmt = AV_PIX_FMT_YUV420P;
    frame->format = ctx->pix_fmt;
    ctx->time_base = {1, fps};
    ctx->framerate = {fps, 1};
    ctx->bit_rate = ctx->rc_max_rate = rate * 1000000;
    ctx->rc_buffer_size = ctx->bit_rate / 4;
    ctx->thread_count = 3;
    ctx->gop_size = fps / 2;
    ctx->max_b_frames = 0;
    ctx->colorspace = AVCOL_SPC_BT709;
    ctx->color_range = AVCOL_RANGE_MPEG;
    require(av_opt_set(ctx->priv_data, "preset", "ultrafast", 0) >= 0 &&
            av_opt_set(ctx->priv_data, "tune", "zerolatency", 0) >= 0 &&
            av_opt_set(ctx->priv_data, "forced-idr", "1", 0) >= 0 &&
            av_opt_set(ctx->priv_data, "x264-params", "repeat-headers=1:scenecut=0", 0) >= 0);
    require(avcodec_open2(ctx, codec, nullptr) >= 0 && av_frame_get_buffer(frame, 32) >= 0);
    scale = sws_getContext(src.width, src.height, AV_PIX_FMT_BGR0,
                           ctx->width, height, ctx->pix_fmt, SWS_FAST_BILINEAR,
                           nullptr, nullptr, nullptr);
    auto coefficients = sws_getCoefficients(SWS_CS_ITU709);
    require(scale && sws_setColorspaceDetails(scale, coefficients, 1, coefficients,
                                              0, 0, 1 << 16, 1 << 16) >= 0);
  }

  void encode(const XImage &src, bool key) {
    const uint8_t *planes[4] = {reinterpret_cast<const uint8_t *>(src.data)};
    int strides[4] = {src.bytes_per_line};
    require(av_frame_make_writable(frame) >= 0);
    if (src.width != ctx->width || src.height != ctx->height ||
        !bgra709(planes[0], strides[0], frame->data, frame->linesize, src.width, src.height))
      require(sws_scale(scale, planes, strides, 0, src.height, frame->data,
                        frame->linesize) == ctx->height);
    frame->pict_type = key ? AV_PICTURE_TYPE_I : AV_PICTURE_TYPE_NONE;
    frame->pts = pts++;
    av_packet_unref(packet);
    require(avcodec_send_frame(ctx, frame) >= 0 &&
            avcodec_receive_packet(ctx, packet) >= 0);
    require(packet->size > 0 && packet->size <= 4194304);
  }
};

int main() {
  try {
    av_log_set_level(AV_LOG_QUIET);
    Grab grab;
    grab.open();
    std::unique_ptr<Encoder> encoder;
    uint32_t request[4]; // little-endian height, fps, Mbps, flags
    while (std::fread(request, sizeof(request), 1, stdin) == 1) {
      auto [h, fps, rate, flags] = request;
      require((h == 540 || h == 720 || h == 1080) &&
              (fps == 30 || fps == 60 || fps == 90 || fps == 120) &&
              rate >= 2 && rate <= 30 && flags <= 2);
      if (!encoder || encoder->ctx->height != int(h) ||
          encoder->ctx->framerate.num != int(fps) ||
          encoder->ctx->bit_rate != rate * 1000000) {
        encoder = std::make_unique<Encoder>();
        encoder->open(*grab.image, h, fps, rate);
        flags |= 1;
      }
      grab.pace(fps, !(flags & 1), flags & 2);
      grab.read();
      auto start = Clock::now();
      encoder->encode(*grab.image, flags & 1);
      auto packet = encoder->packet;
      uint32_t header[] = {static_cast<uint32_t>(packet->size),
                           (packet->flags & AV_PKT_FLAG_KEY) ? 1u : 0u,
                           micros(start - grab.last), micros(Clock::now() - start)};
      require(std::fwrite(header, sizeof(header), 1, stdout) == 1 &&
              std::fwrite(packet->data, packet->size, 1, stdout) == 1 &&
              std::fflush(stdout) == 0);
    }
    return 0;
  } catch (...) {
    return 1;
  }
}

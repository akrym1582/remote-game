#pragma once
#include <EGL/egl.h>
#include <EGL/eglext.h>
#include <GLES2/gl2.h>
#include <GLES2/gl2ext.h>
#include <X11/Xlib.h>
#include <unistd.h>
#include <va/va_drmcommon.h>
#include <vector>
extern "C" {
#include <libavutil/hwcontext_vaapi.h>
}

// X11 VA-API surfaces are exported as DMA-BUF and sampled by OpenGL ES.
// Unsupported drivers/layouts fall back to the managed SDL renderer.
struct Presenter {
  static constexpr auto type = AV_HWDEVICE_TYPE_VAAPI;
  static constexpr auto format = AV_PIX_FMT_VAAPI;
  EGLDisplay display = EGL_NO_DISPLAY;
  EGLContext context = EGL_NO_CONTEXT;
  EGLSurface surface = EGL_NO_SURFACE;
  VADisplay va{};
  GLuint texture{}, program{};
  GLint crop{};
  bool modifiers{};
  PFNEGLCREATEIMAGEKHRPROC createImage{};
  PFNEGLDESTROYIMAGEKHRPROC destroyImage{};
  PFNGLEGLIMAGETARGETTEXTURE2DOESPROC bindImage{};
  AVFrame *previous = nullptr;
  std::vector<EGLint> args;

  void shader(GLenum kind, const char *source) {
    GLuint shader = glCreateShader(kind);
    glShaderSource(shader, 1, &source, nullptr);
    glCompileShader(shader);
    GLint valid = 0;
    glGetShaderiv(shader, GL_COMPILE_STATUS, &valid);
    glAttachShader(program, shader);
    glDeleteShader(shader);
    require(valid);
  }

  void open(AVHWDeviceContext *hw, void *xdisplay, uintptr_t window, bool sync) {
    va = static_cast<AVVAAPIDeviceContext *>(hw->hwctx)->display;
    auto x = static_cast<Display *>(xdisplay);
    XWindowAttributes attrs;
    require(x && va && XGetWindowAttributes(x, window, &attrs));
    display = eglGetDisplay(x);
    require(display != EGL_NO_DISPLAY && eglInitialize(display, nullptr, nullptr));
    auto extensions = eglQueryString(display, EGL_EXTENSIONS);
    require(extensions && strstr(extensions, "EGL_EXT_image_dma_buf_import"));
    modifiers = strstr(extensions, "EGL_EXT_image_dma_buf_import_modifiers") != nullptr;
    createImage = reinterpret_cast<PFNEGLCREATEIMAGEKHRPROC>(eglGetProcAddress("eglCreateImageKHR"));
    destroyImage = reinterpret_cast<PFNEGLDESTROYIMAGEKHRPROC>(eglGetProcAddress("eglDestroyImageKHR"));
    bindImage = reinterpret_cast<PFNGLEGLIMAGETARGETTEXTURE2DOESPROC>(eglGetProcAddress("glEGLImageTargetTexture2DOES"));
    require(createImage && destroyImage && bindImage && eglBindAPI(EGL_OPENGL_ES_API));
    EGLint desired[] = {EGL_SURFACE_TYPE, EGL_WINDOW_BIT, EGL_RENDERABLE_TYPE,
                        EGL_OPENGL_ES2_BIT, EGL_NONE};
    EGLConfig configs[128], selected{};
    EGLint count{};
    require(eglChooseConfig(display, desired, configs, 128, &count));
    for (int i = 0; i < count; ++i) {
      EGLint visual;
      if (eglGetConfigAttrib(display, configs[i], EGL_NATIVE_VISUAL_ID, &visual) &&
          visual == int(XVisualIDFromVisual(attrs.visual))) {
        selected = configs[i];
        break;
      }
    }
    require(selected);
    EGLint options[] = {EGL_CONTEXT_CLIENT_VERSION, 2, EGL_NONE};
    context = eglCreateContext(display, selected, EGL_NO_CONTEXT, options);
    surface = eglCreateWindowSurface(display, selected, window, nullptr);
    require(context && surface && eglMakeCurrent(display, surface, surface, context));
    eglSwapInterval(display, sync ? 1 : 0);
    program = glCreateProgram();
    shader(GL_VERTEX_SHADER, R"(
      attribute vec2 pos;
      uniform vec2 crop;
      varying vec2 uv;
      void main(){
        gl_Position = vec4(pos, 0.0, 1.0);
        uv = (pos * vec2(0.5, -0.5) + 0.5) * crop;
      })");
    shader(GL_FRAGMENT_SHADER, R"(
      #extension GL_OES_EGL_image_external : require
      precision mediump float;
      uniform samplerExternalOES picture;
      varying vec2 uv;
      void main(){ gl_FragColor = texture2D(picture, uv); })");
    glBindAttribLocation(program, 0, "pos");
    glLinkProgram(program);
    GLint linked;
    glGetProgramiv(program, GL_LINK_STATUS, &linked);
    require(linked);
    glUseProgram(program);
    crop = glGetUniformLocation(program, "crop");
    static const GLfloat triangle[] = {-1,-1,3,-1,-1,3};
    glVertexAttribPointer(0, 2, GL_FLOAT, GL_FALSE, 0, triangle);
    glEnableVertexAttribArray(0);
    glGenTextures(1, &texture);
    glBindTexture(GL_TEXTURE_EXTERNAL_OES, texture);
    glTexParameteri(GL_TEXTURE_EXTERNAL_OES, GL_TEXTURE_MIN_FILTER, GL_LINEAR);
    glTexParameteri(GL_TEXTURE_EXTERNAL_OES, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
    previous = av_frame_alloc();
    require(previous && glGetError() == GL_NO_ERROR);
  }

  void draw(AVFrame *frame) {
    auto id = VASurfaceID(uintptr_t(frame->data[3]));
    struct Export {
      VADRMPRIMESurfaceDescriptor data{};
      ~Export() {
        for (uint32_t i = 0; i < data.num_objects && i < 4; i++)
          ::close(data.objects[i].fd);
      }
    } exported;
    auto &d = exported.data;
    require(vaSyncSurface(va, id) == VA_STATUS_SUCCESS);
    require(vaExportSurfaceHandle(va, id, VA_SURFACE_ATTRIB_MEM_TYPE_DRM_PRIME_2,
        VA_EXPORT_SURFACE_READ_ONLY | VA_EXPORT_SURFACE_COMPOSED_LAYERS, &d) == VA_STATUS_SUCCESS);
    auto &layer = d.layers[0];
    require(d.num_layers == 1 && d.num_objects <= 4 && layer.num_planes == 2 &&
            d.fourcc == VA_FOURCC_NV12 && d.width >= unsigned(frame->width) &&
            d.height >= unsigned(frame->height));
    args.assign({EGL_WIDTH, int(d.width), EGL_HEIGHT, int(d.height),
        EGL_LINUX_DRM_FOURCC_EXT, int(layer.drm_format),
        EGL_YUV_COLOR_SPACE_HINT_EXT, EGL_ITU_REC709_EXT,
        EGL_SAMPLE_RANGE_HINT_EXT, EGL_YUV_NARROW_RANGE_EXT});
    for (int i = 0; i < 2; i++) {
      require(layer.object_index[i] < d.num_objects);
      auto &obj = d.objects[layer.object_index[i]];
      int base = EGL_DMA_BUF_PLANE0_FD_EXT + i * 3;
      args.insert(args.end(), {base, obj.fd, base+1, int(layer.offset[i]),
                                base+2, int(layer.pitch[i])});
      auto modifier = obj.drm_format_modifier;
      if (modifier != 0x00ffffffffffffffULL && modifier != 0) {
        require(modifiers);
        int low = EGL_DMA_BUF_PLANE0_MODIFIER_LO_EXT + i * 2;
        args.insert(args.end(), {low, int(modifier), low+1, int(modifier >> 32)});
      }
    }
    args.push_back(EGL_NONE);
    EGLImageKHR image = createImage(display, EGL_NO_CONTEXT, EGL_LINUX_DMA_BUF_EXT, nullptr, args.data());
    require(image != EGL_NO_IMAGE_KHR);
    bindImage(GL_TEXTURE_EXTERNAL_OES, image);
    destroyImage(display, image);
    EGLint w, h;
    require(eglQuerySurface(display, surface, EGL_WIDTH, &w) &&
            eglQuerySurface(display, surface, EGL_HEIGHT, &h));
    int dx = w * frame->height > h * frame->width ? (w - h * frame->width / frame->height)/2 : 0;
    int dy = h * frame->width > w * frame->height ? (h - w * frame->height / frame->width)/2 : 0;
    glViewport(dx, dy, w - 2*dx, h - 2*dy);
    glClear(GL_COLOR_BUFFER_BIT);
    glUniform2f(crop, float(frame->width)/d.width, float(frame->height)/d.height);
    glDrawArrays(GL_TRIANGLES, 0, 3);
    require(glGetError() == GL_NO_ERROR && eglSwapBuffers(display, surface));
    av_frame_unref(previous);
    av_frame_move_ref(previous, frame);
  }
  void close() {
    if (display) {
      eglMakeCurrent(display, EGL_NO_SURFACE, EGL_NO_SURFACE, EGL_NO_CONTEXT);
      if (context) eglDestroyContext(display, context);
      if (surface) eglDestroySurface(display, surface);
      eglTerminate(display);
    }
    av_frame_free(&previous);
  }
};

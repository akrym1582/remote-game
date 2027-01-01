#include "layout.h"
#include "bgra709.h"
#include <array>
#include <cmath>
#include <random>
static_assert(width(720) == 1280 && width(1080) == 1920 && width(540) == 960);
static_assert(level(2, 1080, 60) == 42);
static_assert(level(1, 720, 30) == 93);
static_assert(level(0, 720, 90) == 9 && level(0, 1080, 120) == 12);
static_assert(level(1, 540, 120) == 120 && level(1, 1080, 90) == 150);
static_assert(level(2, 720, 120) == 42 && level(2, 1080, 120) == 51);

int main() {
  // Compare luma and 2x2 averaged chroma against BT.709 limited range.
  std::mt19937 random(42);
  uint8_t input[2][16][4], y[2][16], u[8], v[8];
  uint8_t *planes[]{y[0], u, v};
  int pitch[]{16, 8, 8};
  if (bgra709(&input[0][0][0], 64, planes, pitch, 15, 2)) return 1;
  for (int iteration = 0; iteration < 1000; ++iteration) {
    for (auto &row : input)
      for (auto &pixel : row)
        for (auto &channel : pixel)
          channel = iteration < 2 ? iteration * 255 : random() & 255;
    if (!bgra709(&input[0][0][0], 64, planes, pitch, 16, 2)) break;
    for (int i = 0; i < 8; i++) {
      double cb = 128, cr = 128;
      for (int j = 0; j < 2; j++)
        for (int k = i * 2; k < i * 2 + 2; k++) {
          const auto &p = input[j][k];
          double luma = .2126 * p[2] + .7152 * p[1] + .0722 * p[0];
          if (std::abs(y[j][k] - (16 + 219 * luma / 255)) > 1.5) return 2;
          cb += 56 * (p[0] - luma) / (255 * 1.8556);
          cr += 56 * (p[2] - luma) / (255 * 1.5748);
        }
      if (std::abs(u[i] - cb) > 2 || std::abs(v[i] - cr) > 2) return 3;
    }
  }
}

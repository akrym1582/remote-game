#pragma once
#include <cstdint>

#if defined(__x86_64__) && defined(__GNUC__) && !defined(_WIN32)
#include <tmmintrin.h>
namespace bt709 {
// Limited-range 8-bit BT.709. The two partial dot products and their sum
// fit in signed 16 bits, including the rounding term.
#define SIMD __attribute__((target("ssse3"))) inline
SIMD __m128i dot(__m128i a, __m128i b, __m128i coeff) {
  return _mm_hadd_epi16(_mm_maddubs_epi16(a, coeff),
                        _mm_maddubs_epi16(b, coeff));
}
SIMD __m128i y8(__m128i a, __m128i b) {
  auto sum = dot(a, b, _mm_set1_epi32(8 | 79 << 8 | 23 << 16));
  return _mm_srli_epi16(_mm_add_epi16(sum, _mm_set1_epi16((16 << 7) + 64)), 7);
}
SIMD __m128i half(__m128i a, __m128i b) {
  auto p = _mm_castsi128_ps(a), q = _mm_castsi128_ps(b);
  auto even = _mm_shuffle_ps(p, q, _MM_SHUFFLE(2, 0, 2, 0));
  auto odd = _mm_shuffle_ps(p, q, _MM_SHUFFLE(3, 1, 3, 1));
  return _mm_avg_epu8(_mm_castps_si128(even), _mm_castps_si128(odd));
}
SIMD void chroma(uint8_t *dst, __m128i sum) {
  auto value = _mm_srai_epi16(_mm_add_epi16(sum, _mm_set1_epi16(128)), 8);
  value = _mm_add_epi16(value, _mm_set1_epi16(128));
  _mm_storel_epi64(reinterpret_cast<__m128i *>(dst), _mm_packus_epi16(value, value));
}
SIMD void convert(const uint8_t *src, int pitch, uint8_t *const planes[],
                  const int stride[], int width, int height) {
  const auto u = _mm_set1_epi32(112 | (256 - 86) << 8 | (256 - 26) << 16);
  const auto v = _mm_set1_epi32((256 - 10) | (256 - 102) << 8 | 112 << 16);
  for (int y = 0; y < height; y += 2) {
    for (int x = 0; x < width; x += 16) {
      __m128i pixels[2][4];
      for (int j = 0; j < 2; j++) {
        auto row = src + (y + j) * pitch + x * 4;
        auto out = planes[0] + (y + j) * stride[0] + x;
        auto *p = pixels[j];
        for (int k = 0; k < 4; k++)
          p[k] = _mm_loadu_si128(reinterpret_cast<const __m128i *>(row + k * 16));
        _mm_storeu_si128(reinterpret_cast<__m128i *>(out),
                         _mm_packus_epi16(y8(p[0], p[1]), y8(p[2], p[3])));
      }
      for (int k = 0; k < 4; k++)
        pixels[0][k] = _mm_avg_epu8(pixels[0][k], pixels[1][k]);
      auto a = half(pixels[0][0], pixels[0][1]);
      auto b = half(pixels[0][2], pixels[0][3]);
      chroma(planes[1] + y / 2 * stride[1] + x / 2, dot(a, b, u));
      chroma(planes[2] + y / 2 * stride[2] + x / 2, dot(a, b, v));
    }
  }
}
#undef SIMD
} // namespace bt709
#endif

// No scaling and no tails. Unusual sizes and unsupported CPUs use swscale.
inline bool bgra709(const uint8_t *src, int pitch, uint8_t *const planes[],
                    const int stride[], int width, int height) {
#if defined(__x86_64__) && defined(__GNUC__) && !defined(_WIN32)
  if (width % 16 == 0 && height % 2 == 0 && __builtin_cpu_supports("ssse3")) {
    bt709::convert(src, pitch, planes, stride, width, height);
    return true;
  }
#endif
  return false;
}

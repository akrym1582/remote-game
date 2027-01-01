#pragma once
constexpr int width(int h) { return h * 16 / 9; }
// Throughput floors only, ignoring bit rate, tiles and reference count.
// The encoder chooses the actual level; clients read the bitstream header.
constexpr int level(int codec, int height, int fps) {
  const int pixels = width(height) * height * fps;
  if (codec == 0)
    return pixels <= 19975680 ? 4 : pixels <= 31950720 ? 5 :
           pixels <= 70778880 ? 8 : pixels <= 141557760 ? 9 : 12;
  if (codec == 1)
    return pixels <= 16588800 ? 90 : pixels <= 33177600 ? 93 :
           pixels <= 66846720 ? 120 : pixels <= 133693440 ? 123 : 150;
  const int blocks = ((width(height) + 15) / 16) * ((height + 15) / 16) * fps;
  return blocks <= 108000 ? 31 : blocks <= 216000 ? 32 :
         blocks <= 245760 ? 40 : blocks <= 522240 ? 42 : 51;
}

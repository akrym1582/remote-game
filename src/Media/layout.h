#pragma once
constexpr int width(int h) { return h * 16 / 9; }
constexpr int level(int codec, int height, int fps) {
  return codec == 0
             ? (height == 720 ? (fps == 30 ? 5 : 8) : (fps == 30 ? 8 : 9))
         : codec == 1
             ? (height == 720 ? (fps == 30 ? 93 : 120)
                              : (fps == 30 ? 120 : 123))
             : (height == 720 ? (fps == 30 ? 31 : 32) : (fps == 30 ? 40 : 42));
}

#include "layout.h"
static_assert(width(720) == 1280 && width(1080) == 1920);
static_assert(level(2, 1080, 60) == 42);
static_assert(level(1, 720, 30) == 93);
int main() {}

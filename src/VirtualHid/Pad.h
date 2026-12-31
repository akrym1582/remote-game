#pragma once
#define IOCTL_RG_SUBMIT                                                        \
  CTL_CODE(FILE_DEVICE_UNKNOWN, 0x800, METHOD_BUFFERED, FILE_WRITE_ACCESS)
#pragma pack(push, 1)
typedef struct _PAD_REPORT {
  UCHAR Id;
  USHORT Buttons;
  SHORT Axes[4];
  USHORT Triggers[2];
  UCHAR Hat;
} PAD_REPORT;
#pragma pack(pop)
C_ASSERT(sizeof(PAD_REPORT) == 16);

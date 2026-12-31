#include <ntddk.h>
#include <wdf.h>
#include <hidport.h>
#include <vhf.h>
#include "Pad.h"

DRIVER_INITIALIZE DriverEntry;
EVT_WDF_DRIVER_DEVICE_ADD Add;
EVT_WDF_DEVICE_D0_ENTRY Start;
EVT_WDF_DEVICE_D0_EXIT Stop;
EVT_WDF_FILE_CLEANUP Cleanup;
EVT_WDF_IO_QUEUE_IO_DEVICE_CONTROL Control;
EVT_WDF_TIMER Expired;

// Generic Desktop / Game Pad, report ID 1. No vendor-specific commands.
static UCHAR descriptor[] = {
    0x05, 1,    0x09, 5,    0xa1, 1,    0x85, 1,    0x05, 9,    0x19, 1,
    0x29, 16,   0x15, 0,    0x25, 1,    0x75, 1,    0x95, 16,   0x81, 2,
    0x05, 1,    0x09, 0x30, 0x09, 0x31, 0x09, 0x33, 0x09, 0x34, 0x16, 0,
    0x80, 0x26, 0xff, 0x7f, 0x75, 16,   0x95, 4,    0x81, 2,    0x09, 0x32,
    0x09, 0x35, 0x15, 0,    0x27, 0xff, 0xff, 0,    0,    0x95, 2,    0x81,
    2,    0x09, 0x39, 0x25, 7,    0x35, 0,    0x46, 0x3b, 1,    0x65, 0x14,
    0x75, 4,    0x95, 1,    0x81, 0x42, 0x65, 0,    0x81, 3,    0xc0};
typedef struct _STATE {
  VHFHANDLE Hid;
  WDFTIMER Timer;
  WDFWAITLOCK Lock;
  ULONGLONG Deadline;
} STATE;
WDF_DECLARE_CONTEXT_TYPE_WITH_NAME(STATE, State)

static NTSTATUS Submit(STATE *s, PAD_REPORT *p) {
  HID_XFER_PACKET h = {(PUCHAR)p, sizeof(*p), 1};
  if (!s->Hid)
    return STATUS_DEVICE_NOT_READY;
  return VhfReadReportSubmit(s->Hid, &h);
}
static VOID Neutral(STATE *s) {
  PAD_REPORT p = {0};
  p.Id = 1;
  p.Hat = 8;
  s->Deadline = 0;
  (void)Submit(s, &p);
}
VOID Expired(WDFTIMER timer) {
  STATE *s = State((WDFDEVICE)WdfTimerGetParentObject(timer));
  WdfWaitLockAcquire(s->Lock, NULL);
  if (s->Deadline && KeQueryInterruptTime() >= s->Deadline)
    Neutral(s);
  else if (s->Deadline)
    WdfTimerStart(timer, WDF_REL_TIMEOUT_IN_MS(50));
  WdfWaitLockRelease(s->Lock);
}
VOID Cleanup(WDFFILEOBJECT file) {
  STATE *s = State(WdfFileObjectGetDevice(file));
  WdfWaitLockAcquire(s->Lock, NULL);
  Neutral(s);
  WdfWaitLockRelease(s->Lock);
}
VOID Control(WDFQUEUE q, WDFREQUEST req, size_t out, size_t in, ULONG code) {
  STATE *s = State(WdfIoQueueGetDevice(q));
  NTSTATUS r = STATUS_INVALID_PARAMETER;
  PAD_REPORT *p = NULL;
  if (code == IOCTL_RG_SUBMIT && in == sizeof(*p) && out == 0) {
    r = WdfRequestRetrieveInputBuffer(req, sizeof(*p), (PVOID *)&p, NULL);
    if (NT_SUCCESS(r)) {
      if (p->Id != 1 || p->Hat > 8)
        r = STATUS_INVALID_PARAMETER;
      else {
        WdfWaitLockAcquire(s->Lock, NULL);
        r = Submit(s, p);
        if (NT_SUCCESS(r)) {
          s->Deadline = KeQueryInterruptTime() + 2500000;
          WdfTimerStart(s->Timer, WDF_REL_TIMEOUT_IN_MS(250));
        }
        WdfWaitLockRelease(s->Lock);
      }
    }
  }
  WdfRequestComplete(req, r);
}
NTSTATUS Start(WDFDEVICE device, WDF_POWER_DEVICE_STATE previous) {
  STATE *s = State(device);
  VHF_CONFIG cfg;
  NTSTATUS r;
  UNREFERENCED_PARAMETER(previous);
  VHF_CONFIG_INIT(&cfg, WdfDeviceWdmGetDeviceObject(device),
                  (USHORT)sizeof(descriptor), descriptor);
  cfg.VersionNumber = 1;
  WdfWaitLockAcquire(s->Lock, NULL);
  r = VhfCreate(&cfg, &s->Hid);
  if (NT_SUCCESS(r)) {
    r = VhfStart(s->Hid);
    if (!NT_SUCCESS(r)) {
      VhfDelete(s->Hid, TRUE);
      s->Hid = NULL;
    } else
      Neutral(s);
  }
  WdfWaitLockRelease(s->Lock);
  return r;
}
NTSTATUS Stop(WDFDEVICE device, WDF_POWER_DEVICE_STATE next) {
  STATE *s = State(device);
  UNREFERENCED_PARAMETER(next);
  WdfTimerStop(s->Timer, TRUE);
  WdfWaitLockAcquire(s->Lock, NULL);
  if (s->Hid) {
    Neutral(s);
    VhfDelete(s->Hid, TRUE);
    s->Hid = NULL;
  }
  WdfWaitLockRelease(s->Lock);
  return STATUS_SUCCESS;
}
#define TRY(call)                                                              \
  do {                                                                         \
    NTSTATUS result = (call);                                                  \
    if (!NT_SUCCESS(result))                                                   \
      return result;                                                           \
  } while (0)
NTSTATUS Add(WDFDRIVER driver, PWDFDEVICE_INIT init) {
  DECLARE_CONST_UNICODE_STRING(name, L"\\Device\\RemoteGame");
  DECLARE_CONST_UNICODE_STRING(link, L"\\DosDevices\\Global\\RemoteGame");
  DECLARE_CONST_UNICODE_STRING(acl, L"D:P(A;;GA;;;SY)(A;;GA;;;BA)");
  WDFDEVICE device;
  WDF_OBJECT_ATTRIBUTES attr;
  WDF_PNPPOWER_EVENT_CALLBACKS power;
  WDF_FILEOBJECT_CONFIG file;
  WDF_TIMER_CONFIG timer;
  WDF_IO_QUEUE_CONFIG queue;
  UNREFERENCED_PARAMETER(driver);
  WdfDeviceInitSetExclusive(init, TRUE);
  WdfDeviceInitSetCharacteristics(init, FILE_DEVICE_SECURE_OPEN, TRUE);
  TRY(WdfDeviceInitAssignName(init, &name));
  TRY(WdfDeviceInitAssignSDDLString(init, &acl));
  WDF_FILEOBJECT_CONFIG_INIT(&file, WDF_NO_EVENT_CALLBACK,
                             WDF_NO_EVENT_CALLBACK, Cleanup);
  WdfDeviceInitSetFileObjectConfig(init, &file, WDF_NO_OBJECT_ATTRIBUTES);
  WDF_PNPPOWER_EVENT_CALLBACKS_INIT(&power);
  power.EvtDeviceD0Entry = Start;
  power.EvtDeviceD0Exit = Stop;
  WdfDeviceInitSetPnpPowerEventCallbacks(init, &power);
  WDF_OBJECT_ATTRIBUTES_INIT_CONTEXT_TYPE(&attr, STATE);
  attr.ExecutionLevel = WdfExecutionLevelPassive;
  TRY(WdfDeviceCreate(&init, &attr, &device));
  WDF_OBJECT_ATTRIBUTES_INIT(&attr);
  attr.ParentObject = device;
  TRY(WdfWaitLockCreate(&attr, &State(device)->Lock));
  WDF_TIMER_CONFIG_INIT(&timer, Expired);
  timer.AutomaticSerialization = FALSE;
  attr.ExecutionLevel = WdfExecutionLevelPassive;
  TRY(WdfTimerCreate(&timer, &attr, &State(device)->Timer));
  TRY(WdfDeviceCreateSymbolicLink(device, &link));
  WDF_IO_QUEUE_CONFIG_INIT_DEFAULT_QUEUE(&queue, WdfIoQueueDispatchSequential);
  queue.EvtIoDeviceControl = Control;
  return WdfIoQueueCreate(device, &queue, WDF_NO_OBJECT_ATTRIBUTES, NULL);
}
NTSTATUS DriverEntry(PDRIVER_OBJECT driver, PUNICODE_STRING path) {
  WDF_DRIVER_CONFIG config;
  WDF_DRIVER_CONFIG_INIT(&config, Add);
  return WdfDriverCreate(driver, path, WDF_NO_OBJECT_ATTRIBUTES, &config,
                         WDF_NO_HANDLE);
}

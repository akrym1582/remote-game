"""One RemoteDesktop portal session per authenticated stream. stdout carries FLV only."""
import os
import secrets
import sys
import threading

import dbus
from dbus.mainloop.glib import DBusGMainLoop
import gi

gi.require_version("Gst", "1.0")
from gi.repository import GLib, Gst

SERVICE = "org.freedesktop.portal.Desktop"
PATH = "/org/freedesktop/portal/desktop"
REMOTE = "org.freedesktop.portal.RemoteDesktop"
CAST = "org.freedesktop.portal.ScreenCast"


def token():
    return "rg" + secrets.token_hex(12)


def request(bus, method, *args, **options):
    handle = token()
    options["handle_token"] = handle
    sender = bus.get_unique_name()[1:].replace(".", "_")
    path = f"{PATH}/request/{sender}/{handle}"
    loop = GLib.MainLoop()
    result = []

    def received(status, data):
        if status == 0:
            result.append(data)
        loop.quit()

    listener = bus.add_signal_receiver(received, "Response", "org.freedesktop.portal.Request",
                                       bus_name=SERVICE, path=path)
    try:
        method(*args, dbus.Dictionary(options, signature="sv"))
        loop.run()
    finally:
        listener.remove()
    if not result:
        raise RuntimeError("Desktop sharing was declined")
    return result[0]


def pipeline_for(source, height, fps, mbps):
    width = height * 16 // 9
    return Gst.parse_launch(
        f"{source} ! queue leaky=downstream max-size-buffers=1 max-size-bytes=0 max-size-time=0 ! videoconvert ! videoscale "
        f"! videorate ! video/x-raw,format=I420,width={width},height={height},framerate={fps}/1 "
        f"! x264enc name=encoder threads=3 sliced-threads=true tune=zerolatency speed-preset=ultrafast bitrate={mbps * 1000} "
        f"key-int-max={fps // 2} bframes=0 ! video/x-h264,profile=constrained-baseline,stream-format=avc "
        "! flvmux streamable=true ! fdsink fd=1 sync=false"
    )


def run(height, fps, mbps):
    DBusGMainLoop(set_as_default=True)
    Gst.init(None)
    bus = dbus.SessionBus()
    portal = bus.get_object(SERVICE, PATH)
    remote = dbus.Interface(portal, REMOTE)
    cast = dbus.Interface(portal, CAST)
    session = dbus.ObjectPath(request(bus, remote.CreateSession, session_handle_token=token())["session_handle"])
    loop = GLib.MainLoop()
    bus.add_signal_receiver(lambda *_: loop.quit(), "Closed", "org.freedesktop.portal.Session",
                            bus_name=SERVICE, path=session)
    request(bus, remote.SelectDevices, session, types=dbus.UInt32(3))
    request(bus, cast.SelectSources, session, types=dbus.UInt32(1), multiple=dbus.Boolean(False))
    result = request(bus, remote.Start, session, "")
    if result["devices"] & 3 != 3 or len(result["streams"]) != 1:
        raise RuntimeError("Select one monitor and grant keyboard and pointer access")
    node, properties = result["streams"][0]
    width, logical_height = properties["size"]
    options = dbus.Dictionary({}, signature="sv")
    fd = cast.OpenPipeWireRemote(session, options).take()
    pipeline = pipeline_for(f"pipewiresrc fd={fd} path={int(node)} do-timestamp=true", height, fps, mbps)
    messages = pipeline.get_bus()
    messages.add_signal_watch()
    for event in ("message::error", "message::eos"):
        messages.connect(event, lambda *_: loop.quit())

    def dispatch(line):
        command, *parts = line.split()
        args = list(map(int, parts))
        try:
            if command == "bitrate" and 2 <= args[0] <= 30:
                pipeline.get_by_name("encoder").set_property("bitrate", args[0] * 1000)
            elif command == "key":
                remote.NotifyKeyboardKeysym(session, options, args[0], dbus.UInt32(args[1]))
            elif command == "button":
                remote.NotifyPointerButton(session, options, args[0], dbus.UInt32(args[1]))
            elif command == "scroll":
                remote.NotifyPointerAxisDiscrete(session, options, dbus.UInt32(0), args[0])
            elif command == "move":
                remote.NotifyPointerMotion(session, options, float(args[0]), float(args[1]))
            elif command == "absolute":
                remote.NotifyPointerMotionAbsolute(session, options, dbus.UInt32(node),
                    args[0] * (width - 1) / 65535, args[1] * (logical_height - 1) / 65535)
        except dbus.DBusException:
            loop.quit()
        return False

    def read_input():
        for line in sys.stdin:
            GLib.idle_add(dispatch, line)
        GLib.idle_add(loop.quit)

    threading.Thread(target=read_input, daemon=True).start()
    try:
        if pipeline.set_state(Gst.State.PLAYING) == Gst.StateChangeReturn.FAILURE:
            raise RuntimeError("PipeWire capture failed")
        loop.run()
    finally:
        pipeline.set_state(Gst.State.NULL)
        os.close(fd)


if __name__ == "__main__":
    run(*map(int, sys.argv[1:]))

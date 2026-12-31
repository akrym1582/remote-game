"""Check the exact Wayland encoder pipeline without screen or input permission."""
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "src/Host"))
from wayland import Gst, pipeline_for

Gst.init(None)
assert Gst.ElementFactory.find("pipewiresrc")
pipeline = pipeline_for("videotestsrc num-buffers=10", 720, 30, 4)
try:
    pipeline.set_state(Gst.State.PLAYING)
    message = pipeline.get_bus().timed_pop_filtered(
        15 * Gst.SECOND, Gst.MessageType.EOS | Gst.MessageType.ERROR)
    assert message and message.type == Gst.MessageType.EOS
finally:
    pipeline.set_state(Gst.State.NULL)

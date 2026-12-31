extends Label

func _ready() -> void:
    var mapping := OS.get_environment("REMOTE_GAME_MAPPING")
    if not mapping.is_empty():
        Input.add_joy_mapping(mapping, true)

func _process(_delta: float) -> void:
    text = "Remote Game / SDL3\n"
    for id in Input.get_connected_joypads():
        text += "%s  %s\n" % [Input.get_joy_name(id), Input.get_joy_guid(id)]
        for axis in range(6):
            text += "Axis %d   %.3f\n" % [axis, Input.get_joy_axis(id, axis)]
        text += "Buttons: "
        for button in range(16):
            if Input.is_joy_button_pressed(id, button):
                text += str(button) + " "
        text += "\n"

#!/bin/bash
set -euo pipefail
export XDG_SESSION_TYPE=x11
export XDG_CONFIG_HOME=$(mktemp -d)
export XDG_DATA_HOME=$(mktemp -d)
export NO_AT_BRIDGE=1
export GDK_BACKEND=x11
pulseaudio --start --exit-idle-time=-1
pactl load-module module-null-sink sink_name=VirtualMic
pactl set-default-source VirtualMic.monitor
# Never use a physical device. A separate null sink provides a synthetic mic.
/usr/bin/python3 -I test_app.py ../speech.pcm
NO_AT_BRIDGE=0 timeout 45 /usr/bin/python3 -I test_field.py

#!/bin/bash
# Resets WirePlumber's stored mute for Sable (play a silent stream under its name and unmute it).
W=/tmp/sable-silence.wav; [ -f $W ] || python3 -c "import wave; w=wave.open('$W','wb'); w.setnchannels(2); w.setsampwidth(2); w.setframerate(48000); w.writeframes(b'\0'*48000*4)"
paplay --property=application.name=Sable.exe $W & P=$!; sleep 0.5
for id in $(pactl -f json list sink-inputs | python3 -c 'import json,sys; [print(s["index"]) for s in json.load(sys.stdin) if s["properties"].get("application.name")=="Sable.exe"]'); do pactl set-sink-input-mute $id 0; done; wait $P
grep -h 'application.name:Sable' ~/.local/state/wireplumber/stream-properties | grep -oE '"mute":[a-z]+' | sort -u

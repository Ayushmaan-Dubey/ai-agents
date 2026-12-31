#!/bin/bash
# Gives the Advisor her natural voice.   Run once:  bash ~/code/ai-agents/voice/setup.sh
# Needs the internet this one time (about 500 MB). After that it works without it.
stop() { echo; echo "STOPPED: $1"; exit 1; }
FROM="$(cd "$(dirname "$0")" && pwd)"
TO="$HOME/.local/share/advisor-voice"
WEB="https://github.com/thewh1teagle/kokoro-onnx/releases/download/model-files-v1.0"
mkdir -p "$TO" || stop "Couldn't make $TO."

# uv sets up its own Python, so it can't clash with anything else on your Mac.
if ! command -v uv >/dev/null; then
  command -v brew >/dev/null || stop "Homebrew is missing. Get it from brew.sh, then run this again."
  echo "Getting uv..."
  brew install uv || stop "uv didn't install."
fi

get() { # name, fingerprint. Skips it if it's already here and complete
  if [ "$(shasum -a 256 "$TO/$1" 2>/dev/null | cut -d' ' -f1)" = "$2" ]; then return; fi
  echo "Downloading $1..."
  curl -fL --progress-bar -o "$TO/$1.part" "$WEB/$1" || stop "The download failed. Check the internet and run this again."
  [ "$(shasum -a 256 "$TO/$1.part" | cut -d' ' -f1)" = "$2" ] || stop "$1 isn't the file we expected. Run this again."
  mv "$TO/$1.part" "$TO/$1"
}
get kokoro-v1.0.onnx 7d5df8ecf7d4b1878015a32686053fd0eebe2bc377234608764cc0ef3636a6c5
get voices-v1.0.bin bca610b8308e8d99f32e6fe4197e7ec01679264efed0cac9140fe9c29f1fbf7d

echo "Setting up..."
[ -x "$TO/env/bin/python" ] || uv venv -q --python 3.12 "$TO/env" || stop "Python didn't install."
uv pip install -q --python "$TO/env/bin/python" "kokoro-onnx==0.7.0" || stop "The voice engine didn't install."
cp "$FROM/speak.py" "$TO/speak.py"

"$TO/env/bin/python" "$TO/speak.py" test || stop "The voice didn't work. Send Claude the text above."
afplay "$TO/test0.wav"; afplay "$TO/test1.wav"
rm -f "$TO"/test?.wav
echo "DONE. That was her new voice. Press Play in Unity and she'll use it."

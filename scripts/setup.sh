#!/usr/bin/env bash
set -euo pipefail

sudo apt-get update
sudo apt-get install -y tmux rsync curl git htop unzip psmisc \
  xvfb x11-utils libgl1-mesa-dri libglx-mesa0 mesa-utils \
  libx11-6 libxcursor1 libxrandr2 libxi6 libxinerama1 libxxf86vm1 libglu1-mesa libvulkan1 mesa-vulkan-drivers

if ! command -v uv >/dev/null 2>&1; then
  curl -LsSf https://astral.sh/uv/install.sh | sh
fi
export PATH="$HOME/.local/bin:$PATH"

mkdir -p ~/gamemind/build ~/gamemind/configs ~/gamemind/results
cd ~/gamemind
UV_VENV_CLEAR=1 uv venv --python 3.10.12 .venv
source .venv/bin/activate

uv pip install \
  --extra-index-url https://download.pytorch.org/whl/cpu \
  --index-strategy unsafe-best-match \
  "torch==2.8.0+cpu" "mlagents==1.1.0" "setuptools<81" tensorboard

python -c "import torch, onnx, mlagents; print('READY | Torch:', torch.__version__, '| ONNX:', onnx.__version__)"
xvfb-run -a -s "-screen 0 640x480x24" glxinfo | grep -i "OpenGL renderer" || true
mlagents-learn --help | head -n 5

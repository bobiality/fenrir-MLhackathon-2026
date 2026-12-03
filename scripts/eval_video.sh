#!/usr/bin/env bash
# eval_video.sh <frameDir> <out.mp4> : PNG frames (25 fps sim-time) -> mp4 + 4x4 contact sheets every 2 s for review.
set -e
F="$1"; O="$2"
ffmpeg -y -loglevel error -framerate 25 -i "$F/f%06d.png" -c:v libx264 -pix_fmt yuv420p -crf 23 "$O"
mkdir -p "${O%.mp4}_sheets"
ffmpeg -y -loglevel error -i "$O" -vf "fps=0.5,scale=480:-1,tile=4x4" "${O%.mp4}_sheets/sheet_%03d.jpg"
ls -la "$O" "${O%.mp4}_sheets"

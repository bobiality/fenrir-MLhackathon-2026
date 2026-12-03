#!/usr/bin/env bash
# usage: gm_launch_s2.sh <build_name> <config.yaml> <run_id> <init_from_run_id>   (Stage 2; never --no-graphics)
set -uo pipefail
BUILD=$1; CFG=$2; RUN=$3; INIT=$4
VM=$(hostname -s)
cd ~/gamemind
source .venv/bin/activate
ENV=$HOME/gamemind/build/$BUILD/GameMind.x86_64
chmod +x "$ENV"
pkill -f GameMind.x86_64 || true
RES="--initialize-from=$INIT"; if [ -d results/$RUN ]; then RES="--resume"; fi
tmux kill-session -t train 2>/dev/null || true
tmux kill-session -t sync 2>/dev/null || true
tmux new-session -d -s train "xvfb-run -a -s '-screen 0 640x480x24' mlagents-learn configs/$CFG --env=$ENV --run-id=$RUN --num-envs=6 --time-scale=10 $RES 2>&1 | tee -a train_$RUN.log"
tmux new-session -d -s sync "while true; do sleep 600; gsutil -m -q rsync -r ~/gamemind/results/$RUN gs://gamemind-ckpts-2026/stage2/$VM/results/$RUN; gsutil -q cp ~/gamemind/train_$RUN.log gs://gamemind-ckpts-2026/stage2/$VM/; date; done"
echo "started $RUN on $VM ($RES)"

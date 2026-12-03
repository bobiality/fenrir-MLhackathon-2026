#!/usr/bin/env bash
# usage: gm_launch.sh smoke|train <build_name> <config.yaml> <run_id> [init_from_run_id]
# Never uses --no-graphics (RobotCameraSensor 32x32 needs rendering) -> xvfb + Mesa llvmpipe.
set -uo pipefail
MODE=$1; BUILD=$2; CFG=$3; RUN=$4; INIT=${5:-}
VM=$(hostname -s)
cd ~/gamemind
source .venv/bin/activate
ENV=$HOME/gamemind/build/$BUILD/GameMind.x86_64
chmod +x "$ENV"
XV='xvfb-run -a -s "-screen 0 640x480x24"'
if [ "$MODE" = smoke ]; then
  rm -rf results/smoke_$RUN
  timeout 150 bash -c "$XV mlagents-learn configs/$CFG --env=$ENV --run-id=smoke_$RUN --num-envs=8 --time-scale=10 --force" > smoke_$RUN.log 2>&1
  echo "---- smoke tail"; grep -E "Step:|Error|error|Exception|Connected" smoke_$RUN.log | tail -n 15
  pkill -f GameMind.x86_64 || true
  exit 0
fi
RES=""; if [ -d results/$RUN ]; then RES="--resume"; elif [ -n "$INIT" ]; then RES="--initialize-from=$INIT"; fi
tmux kill-session -t train 2>/dev/null || true
tmux kill-session -t sync 2>/dev/null || true
tmux new-session -d -s train "$XV mlagents-learn configs/$CFG --env=$ENV --run-id=$RUN --num-envs=8 --time-scale=10 $RES 2>&1 | tee -a train_$RUN.log"
tmux new-session -d -s sync "while true; do sleep 600; gsutil -m -q rsync -r ~/gamemind/results gs://gamemind-ckpts-2026/night1/$VM/results; gsutil -q cp ~/gamemind/train_$RUN.log gs://gamemind-ckpts-2026/night1/$VM/; date; done"
echo "started $RUN on $VM ($RES)"

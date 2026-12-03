#!/usr/bin/env bash
# usage: gm_launch_s3.sh <build_name> <config.yaml> <run_id> <init_from_run_id> [num_envs]
# Stage 3 (930882f geometry): gracefully stops the running trainer (SIGINT -> checkpoint saved),
# final-syncs the old run, then starts <run_id> initialized from <init_from_run_id>. Never --no-graphics.
set -uo pipefail
BUILD=$1; CFG=$2; RUN=$3; INIT=$4; NENV=${5:-6}
VM=$(hostname -s)
cd ~/gamemind
source .venv/bin/activate
ENV=$HOME/gamemind/build/$BUILD/GameMind.x86_64
[ -x "$ENV" ] || chmod +x "$ENV" || { echo "no build $ENV"; exit 1; }
[ -f configs/$CFG ] || { echo "no config $CFG"; exit 1; }

if pgrep -f 'bin/mlagents-learn' >/dev/null; then
  OLD=$(ps -eo args | grep -m1 '[b]in/mlagents-learn' | sed -n 's/.*--run-id=\([^ ]*\).*/\1/p')
  echo "stopping $OLD (SIGINT)"
  pkill -INT -f 'bin/mlagents-learn'
  for i in $(seq 1 90); do pgrep -f 'bin/mlagents-learn' >/dev/null || break; sleep 2; done
  pgrep -f 'bin/mlagents-learn' >/dev/null && { echo "trainer did not exit, SIGTERM"; pkill -TERM -f 'bin/mlagents-learn'; sleep 10; }
  tmux kill-session -t sync 2>/dev/null || true
  tmux kill-session -t train 2>/dev/null || true
  pkill -f GameMind.x86_64 || true
  if [ -n "$OLD" ] && [ -d results/$OLD ]; then
    ls -la --time-style=+%H:%M results/$OLD/RobotAgent/checkpoint.pt
    gsutil -m -q rsync -r results/$OLD gs://gamemind-ckpts-2026/stage2/$VM/results/$OLD
    gsutil -q cp train_$OLD.log gs://gamemind-ckpts-2026/stage2/$VM/ || true
    echo "final sync of $OLD done"
  fi
fi
[ -f results/$INIT/RobotAgent/checkpoint.pt ] || { echo "no checkpoint for $INIT"; exit 1; }
RES="--initialize-from=$INIT"; if [ -d results/$RUN ]; then RES="--resume"; fi
tmux new-session -d -s train "xvfb-run -a -s '-screen 0 640x480x24' mlagents-learn configs/$CFG --env=$ENV --run-id=$RUN --num-envs=$NENV --time-scale=10 $RES 2>&1 | tee -a train_$RUN.log"
tmux new-session -d -s sync "while true; do sleep 600; gsutil -m -q rsync -r ~/gamemind/results/$RUN gs://gamemind-ckpts-2026/stage3/$VM/results/$RUN; gsutil -q cp ~/gamemind/train_$RUN.log gs://gamemind-ckpts-2026/stage3/$VM/; date; done"
echo "started $RUN on $VM ($RES, $NENV envs, build $BUILD)"

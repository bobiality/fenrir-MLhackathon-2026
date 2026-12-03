#!/usr/bin/env bash
# usage: gm_launch_s4.sh <build_name> <config.yaml> <run_id> <src_vm> <src_run> <src_step>
#   e.g. gm_launch_s4.sh Linux_S4_A s4_gauntlet_A.yaml s4_A gm-3 s3h_gauntlet_gm3 39999xxx
# Stage 4 (2026-11-29): init from an exact checkpoint RobotAgent-<src_step>.pt (local results/, else GCS stage3h/<src_vm>/),
# via results/s4init_<run_id>/RobotAgent/checkpoint.pt + --initialize-from (weights + normalizer, step counter restarts at 0).
# Existing results/<run_id> -> --resume. 15 envs, Mesa/OMP threads 2, rsync every 10 min to stage4/<vm>/. Never --no-graphics.
# Stop with: bash ~/gamemind/gm_stop.sh stage4
set -uo pipefail
BUILD=$1; CFG=$2; RUN=$3; SVM=$4; SRUN=$5; SSTEP=$6; NENV=${NENV:-15}
VM=$(hostname -s)
cd ~/gamemind
export LP_NUM_THREADS=2 OMP_NUM_THREADS=2 MKL_NUM_THREADS=2
source .venv/bin/activate
ENV=$HOME/gamemind/build/$BUILD/GameMind.x86_64
[ -x "$ENV" ] || chmod +x "$ENV" || { echo "no build $ENV"; exit 1; }
[ -f configs/$CFG ] || { echo "no config configs/$CFG"; exit 1; }
pgrep -f 'mlagents-lear[n] configs' >/dev/null && { echo "trainer still running (gm_stop.sh first)"; exit 1; }
INIT=s4init_$RUN
if [ -d results/$RUN ]; then RES="--resume"; else
  mkdir -p results/$INIT/RobotAgent
  SRC=results/$SRUN/RobotAgent/RobotAgent-$SSTEP.pt
  if [ -f "$SRC" ]; then cp "$SRC" results/$INIT/RobotAgent/checkpoint.pt
  else gsutil -q cp gs://gamemind-ckpts-2026/stage3h/$SVM/results/$SRUN/RobotAgent/RobotAgent-$SSTEP.pt results/$INIT/RobotAgent/checkpoint.pt || { echo "cannot fetch $SRUN/$SSTEP"; exit 1; }; fi
  echo "init $INIT <- $SVM/$SRUN/RobotAgent-$SSTEP.pt ($(stat -c %s results/$INIT/RobotAgent/checkpoint.pt) bytes)"
  RES="--initialize-from=$INIT"
fi
tmux kill-session -t train 2>/dev/null || true
tmux kill-session -t sync 2>/dev/null || true
pkill -f GameMind.x86_64 || true
tmux new-session -d -s train "export LP_NUM_THREADS=2 OMP_NUM_THREADS=2 MKL_NUM_THREADS=2; xvfb-run -a -s '-screen 0 640x480x24' mlagents-learn configs/$CFG --env=$ENV --run-id=$RUN --num-envs=$NENV --time-scale=10 $RES 2>&1 | tee -a train_$RUN.log"
tmux new-session -d -s sync "while true; do sleep 600; gsutil -m -q rsync -r ~/gamemind/results/$RUN gs://gamemind-ckpts-2026/stage4/$VM/results/$RUN; gsutil -q cp ~/gamemind/train_$RUN.log gs://gamemind-ckpts-2026/stage4/$VM/; date; done"
echo "$(date -u) started $RUN on $VM ($RES, $NENV envs, build $BUILD, cfg $CFG)"

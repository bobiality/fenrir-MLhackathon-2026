# Night 1 — internal tournament results (2026-11-28)

**Finalists for live viewing in `Turnaj.unity`: `gm2_20M` (#1) and `gm2_15M` (#2).**
Ready-made teams: `Assets/_EvalTemp/Finalists/Team_gm2_20M.asset`, `Team_gm2_15M.asset` (temp prefab copies of TriShield with the model assigned; the original `Assets/OurTeam/Bot_v1_TriShield.prefab` is untouched).
Recommended Stage 2 init checkpoint: `Night1_Harvest\gm2_stage15_g995\RobotAgent\RobotAgent-20000099.onnx` (+ matching `.pt`).

## STEP 1 — training runs (TensorBoard, final values)

| run | steps | σ continuous (final) | Policy/Entropy | discrete arm entropy (≈ coin-flip) | KO rate trend (5M windows) | note |
|---|---|---|---|---|---|---|
| gm1_attack_sp | 20M | 0.69 / 0.67 | 2.734 | 0.60 | .70 → .60 | |
| gm2_stage15_g995 | 20M | 0.70 / 0.69 | 2.792 | 0.64 | .60 → .44 | γ 0.995 |
| gm3_deep_sp | 20M | 0.54 / 0.535 | 2.451 | 0.55 | .62 → .54 | lowest σ |
| gm_laptop_sp | 20M | 0.71 / 0.79 | 2.834 | 0.61 | ~.35 | 15M ckpt = RobotAgent-14999998 |
| gm_2070_ppo (pure PPO) | 26.5M | 1.77 / 1.74 | 3.636 | 0.56 | ~.30 | `RobotAgent.onnx` in run dir is a stale 1.35M export — use the numbered ckpt |

TB "KO rate" falls during self-play in all runs (opponents get tougher), so it is not a strength metric — the tournament below is.

## Method

Temporary player `Dist/Eval*/GameMindEval.exe` built by `Assets/Editor/OurTeamTournament.cs` from `Assets/_EvalTemp/` (scene + `EvalRunner.cs`, delete the folder before submission). Rules ported 1:1 from `TournamentManager.cs`/`MatchRules.cs`: `NeutralArena` re-instantiated per round, spawn via `PlaceAtMarker` (home side alternates, mirror-respawn clearance 0.5 m), InferenceOnly + ForceAgentCamera, 90 s rounds, `ResolveTimeout` on HP, Bo3, knockout/falls/respawn handling, sudden death from round 3, league points 3/2/1/0. Robot prefabs untouched; models are assigned to spawned instances at runtime. `fixedDeltaTime` 0.02 unchanged; speed-up via `captureFramerate=50` + 6 isolated cells × 4 processes (~29× real time). Separate `*_det.onnx` assets for DeterministicInference (Academy caches ModelRunner by model+device, ignoring the det flag).

Deviations from the live TM (documented, do not affect the fight itself): cells 250 m apart (camera far-clip 1000 m, robot cams see only layer RobotView), countdown 4.5 s → 1 s freeze, draw-replays capped at 2 then sudden death, sudden-death cap 60 s, max 5 rounds (undecided → 1 pt each). External 2025 bots have obs=7 (RobotAgent sends 10, truncated) — they are effectively broken and won 0/200 rounds, so they are useless as sparring partners.

Statistical caveat: per-bot round-win SE ≈ 6–7 %, so neighbours within ~0.3 Pts/M are not separable.

### A1. Round robin among our 10 policies (2 Bo3 per pair, TeamA swapped)

| # | bot | M | Pts | Pts/M | Match W% | Rnds | Round W% | KO% of wins | KO'd% of losses | Draw% | avg HP left | falls/rnd | dmg dealt/rnd | dmg taken/rnd | fight s/rnd |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | gm2_20M | 18 | 40 | 2.22 | 78 | 48 | 67 | 12 | 7 | 4 | 55% | 0.02 | 4.42 | 4.14 | 86 |
| 2 | gm2_15M | 18 | 36 | 2.00 | 67 | 45 | 60 | 7 | 7 | 7 | 54% | 0.04 | 4.12 | 4.17 | 89 |
| 3 | gm1_20M | 18 | 31 | 1.72 | 61 | 51 | 53 | 22 | 10 | 6 | 42% | 0.10 | 4.58 | 4.47 | 85 |
| 4 | ppo2070_26.5M | 18 | 29 | 1.61 | 56 | 46 | 50 | 35 | 30 | 7 | 42% | 0.11 | 4.67 | 4.47 | 80 |
| 5 | ppo2070_20M | 18 | 25 | 1.39 | 44 | 43 | 47 | 25 | 30 | 0 | 36% | 0.12 | 4.68 | 4.64 | 82 |
| 6 | gm3_20M | 18 | 24 | 1.33 | 39 | 45 | 44 | 20 | 28 | 0 | 36% | 0.11 | 4.69 | 4.44 | 85 |
| 7 | laptop_15M | 18 | 23 | 1.28 | 44 | 45 | 44 | 30 | 24 | 0 | 39% | 0.02 | 4.57 | 4.82 | 82 |
| 8 | laptop_20M | 18 | 23 | 1.28 | 39 | 42 | 40 | 29 | 9 | 5 | 40% | 0.05 | 4.41 | 4.74 | 84 |
| 9 | gm1_15M | 18 | 20 | 1.11 | 39 | 45 | 40 | 11 | 33 | 0 | 34% | 0.07 | 4.33 | 4.49 | 81 |
| 10 | gm3_15M | 18 | 19 | 1.06 | 33 | 46 | 37 | 29 | 21 | 2 | 42% | 0.02 | 4.30 | 4.44 | 83 |

### A2. Ours overall (round robin + vs external sparring)

| # | bot | M | Pts | Pts/M | Match W% | Rnds | Round W% | KO% of wins | KO'd% of losses | Draw% | avg HP left | falls/rnd | dmg dealt/rnd | dmg taken/rnd | fight s/rnd |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | gm2_20M | 28 | 70 | 2.50 | 86 | 68 | 76 | 19 | 7 | 3 | 59% | 0.06 | 4.37 | 3.79 | 83 |
| 2 | gm2_15M | 28 | 66 | 2.36 | 79 | 66 | 71 | 19 | 7 | 6 | 61% | 0.03 | 3.99 | 3.67 | 85 |
| 3 | gm1_20M | 28 | 61 | 2.18 | 75 | 71 | 66 | 30 | 10 | 4 | 51% | 0.07 | 4.55 | 4.00 | 84 |
| 4 | ppo2070_26.5M | 28 | 59 | 2.11 | 71 | 67 | 64 | 37 | 30 | 6 | 51% | 0.09 | 4.54 | 3.86 | 78 |
| 5 | ppo2070_20M | 28 | 55 | 1.96 | 64 | 64 | 62 | 35 | 30 | 2 | 49% | 0.08 | 4.53 | 3.91 | 78 |
| 6 | gm3_20M | 28 | 54 | 1.93 | 61 | 65 | 62 | 32 | 28 | 0 | 46% | 0.09 | 4.64 | 4.03 | 81 |
| 7 | laptop_15M | 28 | 53 | 1.89 | 64 | 66 | 61 | 35 | 24 | 2 | 49% | 0.02 | 4.46 | 4.16 | 79 |
| 8 | laptop_20M | 28 | 53 | 1.89 | 61 | 62 | 60 | 41 | 9 | 3 | 51% | 0.03 | 4.29 | 4.10 | 77 |
| 9 | gm1_15M | 28 | 50 | 1.79 | 61 | 65 | 58 | 24 | 33 | 0 | 46% | 0.05 | 4.33 | 3.96 | 80 |
| 10 | gm3_15M | 28 | 49 | 1.75 | 57 | 66 | 56 | 46 | 21 | 2 | 51% | 0.02 | 4.36 | 3.98 | 79 |

### A3. Ours vs external sparring only (external bots listed with their own totals)

| # | bot | M | Pts | Pts/M | Match W% | Rnds | Round W% | KO% of wins | KO'd% of losses | Draw% | avg HP left | falls/rnd | dmg dealt/rnd | dmg taken/rnd | fight s/rnd |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 1 | laptop_20M | 10 | 30 | 3.00 | 100 | 20 | 100 | 50 | 0 | 0 | 73% | 0.00 | 4.06 | 2.74 | 63 |
| 2 | gm3_15M | 10 | 30 | 3.00 | 100 | 20 | 100 | 60 | 0 | 0 | 73% | 0.00 | 4.49 | 2.92 | 68 |
| 3 | gm1_20M | 10 | 30 | 3.00 | 100 | 20 | 100 | 40 | 0 | 0 | 73% | 0.00 | 4.47 | 2.80 | 80 |
| 4 | gm1_15M | 10 | 30 | 3.00 | 100 | 20 | 100 | 35 | 0 | 0 | 72% | 0.00 | 4.35 | 2.75 | 78 |
| 5 | gm2_20M | 10 | 30 | 3.00 | 100 | 20 | 100 | 30 | 0 | 0 | 68% | 0.15 | 4.25 | 2.96 | 76 |
| 6 | gm3_20M | 10 | 30 | 3.00 | 100 | 20 | 100 | 45 | 0 | 0 | 68% | 0.05 | 4.54 | 3.08 | 72 |
| 7 | gm2_15M | 10 | 30 | 3.00 | 100 | 21 | 95 | 35 | 0 | 5 | 76% | 0.00 | 3.71 | 2.61 | 76 |
| 8 | ppo2070_20M | 10 | 30 | 3.00 | 100 | 21 | 95 | 45 | 0 | 5 | 76% | 0.00 | 4.21 | 2.41 | 71 |
| 9 | ppo2070_26.5M | 10 | 30 | 3.00 | 100 | 21 | 95 | 40 | 0 | 5 | 73% | 0.05 | 4.24 | 2.51 | 73 |
| 10 | laptop_15M | 10 | 30 | 3.00 | 100 | 21 | 95 | 40 | 0 | 5 | 71% | 0.00 | 4.23 | 2.75 | 72 |
| 11 | ext_Panzeres | 20 | 0 | 0.00 | 0 | 44 | 0 | 0 | 10 | 9 | 46% | 0.41 | 2.73 | 2.65 | 87 |
| 12 | ext_Santabumpers | 20 | 0 | 0.00 | 0 | 40 | 0 | 0 | 10 | 0 | 26% | 0.10 | 2.32 | 4.06 | 87 |
| 13 | ext_GREGORI | 20 | 0 | 0.00 | 0 | 40 | 0 | 0 | 55 | 0 | 9% | 0.07 | 3.97 | 5.55 | 70 |
| 14 | ext_ReferenceBot | 20 | 0 | 0.00 | 0 | 40 | 0 | 0 | 62 | 0 | 6% | 0.05 | 1.32 | 3.89 | 55 |
| 15 | ext_JobB | 20 | 0 | 0.00 | 0 | 40 | 0 | 0 | 72 | 0 | 6% | 0.53 | 3.41 | 5.27 | 63 |

### A4. Head-to-head (rounds)

| row beats col (rounds won/played) | gm1_20M | gm1_15M | gm2_20M | gm2_15M | gm3_20M | gm3_15M | laptop_20M | laptop_15M | ppo2070_26.5M | ppo2070_20M | ReferenceBot | Santabumpers | Panzeres | GREGORI | JobB |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| **gm1_20M** | — | 2/6 | 3/6 | 1/6 | 4/6 | 4/7 | 2/4 | 3/5 | 4/6 | 4/5 | 4/4 | 4/4 | 4/4 | 4/4 | 4/4 |
| **gm1_15M** | 4/6 | — | 0/4 | 2/6 | 3/5 | 3/5 | 2/5 | 2/5 | 2/5 | 0/4 | 4/4 | 4/4 | 4/4 | 4/4 | 4/4 |
| **gm2_20M** | 3/6 | 4/4 | — | 4/6 | 4/4 | 4/6 | 4/6 | 3/6 | 3/5 | 3/5 | 4/4 | 4/4 | 4/4 | 4/4 | 4/4 |
| **gm2_15M** | 4/6 | 4/6 | 0/6 | — | 2/4 | 3/5 | 4/4 | 4/4 | 3/5 | 3/5 | 4/4 | 4/4 | 4/5 | 4/4 | 4/4 |
| **gm3_20M** | 2/6 | 2/5 | 0/4 | 2/4 | — | 3/5 | 3/5 | 2/5 | 3/5 | 3/6 | 4/4 | 4/4 | 4/4 | 4/4 | 4/4 |
| **gm3_15M** | 2/7 | 2/5 | 2/6 | 2/5 | 2/5 | — | 4/4 | 1/5 | 2/5 | 0/4 | 4/4 | 4/4 | 4/4 | 4/4 | 4/4 |
| **laptop_20M** | 2/4 | 3/5 | 2/6 | 0/4 | 2/5 | 0/4 | — | 4/4 | 2/6 | 2/4 | 4/4 | 4/4 | 4/4 | 4/4 | 4/4 |
| **laptop_15M** | 2/5 | 3/5 | 3/6 | 0/4 | 3/5 | 4/5 | 0/4 | — | 1/5 | 4/6 | 4/4 | 4/4 | 4/5 | 4/4 | 4/4 |
| **ppo2070_26.5M** | 1/6 | 3/5 | 2/5 | 2/5 | 2/5 | 3/5 | 2/6 | 4/5 | — | 4/4 | 4/4 | 4/4 | 4/5 | 4/4 | 4/4 |
| **ppo2070_20M** | 1/5 | 4/4 | 2/5 | 2/5 | 3/6 | 4/4 | 2/4 | 2/6 | 0/4 | — | 4/4 | 4/4 | 4/5 | 4/4 | 4/4 |
| **ext_ReferenceBot** | 0/4 | 0/4 | 0/4 | 0/4 | 0/4 | 0/4 | 0/4 | 0/4 | 0/4 | 0/4 | — |  |  |  |  |
| **ext_Santabumpers** | 0/4 | 0/4 | 0/4 | 0/4 | 0/4 | 0/4 | 0/4 | 0/4 | 0/4 | 0/4 |  | — |  |  |  |
| **ext_Panzeres** | 0/4 | 0/4 | 0/4 | 0/5 | 0/4 | 0/4 | 0/4 | 0/5 | 0/5 | 0/5 |  |  | — |  |  |
| **ext_GREGORI** | 0/4 | 0/4 | 0/4 | 0/4 | 0/4 | 0/4 | 0/4 | 0/4 | 0/4 | 0/4 |  |  |  | — |  |
| **ext_JobB** | 0/4 | 0/4 | 0/4 | 0/4 | 0/4 | 0/4 | 0/4 | 0/4 | 0/4 | 0/4 |  |  |  |  | — |

Round end reasons (A): {'Knockout': 131, 'TimeoutDraw': 11, 'Timeout': 287, 'SuddenDeath': 3}; matches 190, rounds 432


## B. Stochastic vs DeterministicInference (Top-4)

Top-4 by RR Pts/M: gm2_20M, gm2_15M, gm1_20M, ppo2070_26.5M. Each subject played as stochastic and as `_det` vs every stochastic Top-4 opponent, 2 matches per side (128 matches).

### B1. Clean paired comparison — vs the 3 *other* Top-4 bots (12 matches each)

| policy | stoch Pts/M | stoch rounds | det Pts/M | det rounds | Δ Pts/M |
|---|---|---|---|---|---|
| gm2_20M | 1.67 | 14/26 (54 %) | 1.83 | 20/32 (62 %) | +0.17 |
| gm2_15M | 1.33 | 12/26 (46 %) | 1.83 | 18/32 (56 %) | +0.50 |
| ppo2070_26.5M | 1.67 | 16/30 (53 %) | 2.00 | 18/28 (64 %) | +0.33 |
| gm1_20M | 0.50 | 6/28 (21 %) | 0.50 | 6/30 (20 %) | 0 |

Det vs its own stochastic twin (4 matches): gm2_20M 4/8 rounds, gm2_15M 4/10, gm1_20M 4/8, ppo2070 8/12.

Verdict: det is equal or slightly better for all 4 (+0.0…+0.5 Pts/M), consistently in direction but **not significant** at n=12 (SE ≈ 0.3 Pts/M). Det makes gm2 take less damage (dmg taken/rnd 3.83 vs 4.21). Using `m_DeterministicInference=true` on the submitted prefab is validator-legal but not explicitly ruled on — **ask organizers first**.

### B2. Raw table from the script (stoch rows include mirror and twin matches)

| policy | variant | M | Pts/M | Round W% | KO% of wins | avg HP left | falls/rnd | dmg dealt/rnd | dmg taken/rnd |
|---|---|---|---|---|---|---|---|---|---|
| gm1_20M | stoch | 24 | 1.00 | 55 | 24 | 33% | 0.03 | 4.52 | 4.82 |
| gm1_20M | det | 16 | 0.75 | 26 | 0 | 45% | 0.05 | 3.94 | 4.05 |
| gm2_15M | stoch | 24 | 1.50 | 66 | 0 | 57% | 0.00 | 3.74 | 3.99 |
| gm2_15M | det | 16 | 1.62 | 50 | 18 | 61% | 0.05 | 4.06 | 3.22 |
| gm2_20M | stoch | 24 | 1.58 | 66 | 11 | 51% | 0.03 | 4.03 | 4.21 |
| gm2_20M | det | 16 | 1.75 | 57 | 8 | 55% | 0.00 | 4.27 | 3.83 |
| ppo2070_26.5M | stoch | 24 | 1.50 | 61 | 15 | 45% | 0.09 | 4.77 | 4.49 |
| ppo2070_26.5M | det | 16 | 2.00 | 57 | 8 | 49% | 0.04 | 4.58 | 4.36 |

### C. Top-4 mini-league (all stochastic matches among Top-4, RR + B phase, mirrors excluded)

| # | bot | M | Pts/M | rounds won |
|---|---|---|---|---|
| 1 | **gm2_20M** | 30 | 2.23 | 48/67 (72 %) |
| 2 | **gm2_15M** | 30 | 1.63 | 37/68 (54 %) |
| 3 | ppo2070_26.5M | 30 | 1.30 | 33/75 (44 %) |
| 4 | gm1_20M | 30 | 0.83 | 22/70 (31 %) |

gm2_20M is the only bot clearly separated from the rest (72 % ± 5.5 %). gm1_20M won the two short video sets vs gm2_20M (2:0) but over 30 matches it is last of the Top-4 → the videos were noise.

## D. Behaviour (track.csv, 5 Hz; B-phase, ~50k samples per stochastic bot)

| bot | samples | avg dist m | contact% (<0.5 m) | avg speed m/s | avg radius m | near wall% (>1.6 m) | avg nose-to-enemy ° | enemy in front cone% | I'm behind enemy% | enemy behind me% |
|---|---|---|---|---|---|---|---|---|---|---|
| gm1_20M | 50416 | 0.82 | 20 | 0.77 | 1.32 | 39 | 47 | 63 | 6 | 9 |
| gm1_20M_det | 16392 | 0.80 | 22 | 0.66 | 1.32 | 40 | 41 | 68 | 3 | 8 |
| gm2_15M | 50422 | 0.82 | 21 | 0.65 | 1.28 | 29 | 29 | 83 | 2 | 3 |
| gm2_15M_det | 19260 | 0.85 | 27 | 0.66 | 1.36 | 38 | 23 | 89 | 6 | 4 |
| gm2_20M | 52330 | 0.89 | 14 | 0.73 | 1.31 | 32 | 27 | 84 | 5 | 2 |
| gm2_20M_det | 18360 | 0.82 | 25 | 0.64 | 1.38 | 39 | 32 | 81 | 6 | 6 |
| ppo2070_26.5M | 56668 | 0.93 | 10 | 0.87 | 1.29 | 34 | 31 | 77 | 3 | 2 |
| ppo2070_26.5M_det | 19932 | 0.95 | 7 | 0.92 | 1.35 | 39 | 29 | 79 | 3 | 2 |


Columns: contact = dist < 0.5 m; near wall = > 1.6 m from arena centre; "I'm behind enemy" = I am in the enemy's rear cone (ButtMarker side).

Observations (videos + tracks):
- All bots engage within ~2 s and spend most of the round in a clinch, often pinned against the wall/corner; HP drops to ~2/3 within the first 10 s, then the grind is slow.
- Rounds are decided by HP at the buzzer: Timeout 287 vs Knockout 131 of 432 RR rounds. Taking less damage matters as much as dealing it → gm2 (γ 0.995) wins by attrition (lowest dmg taken, highest HP left).
- gm2 keeps the enemy in its front cone 83–84 % and rarely exposes its back (2–3 %); gm1 is more aggressive (more KOs, 30 % "behind enemy" in short clips) but takes more damage and loses on HP.
- ppo2070 (pure PPO vs fixed opponent) circles at speed with little contact (7–10 %) — scores via KO occasionally, weak at attrition.
- Nobody exploits the rear ButtMarker systematically (≤ 6 % behind-enemy over 50k samples) → Stage 2 opportunity (flank/rear reward).

## E. Videos (record & review)

| file | content |
|---|---|
| `Dist/EvalRuns/smoke/gm1_vs_gm3.mp4` | smoke test gm3_20M vs gm1_20M |
| `Dist/EvalRuns/vid1/night1_3matches.mp4` | gm1_20M–gm3_20M 2:0, laptop_20M–gm2_20M 2:1 (SD), gm3_20M–ppo2070 2:1 |
| `Dist/EvalRuns/vid2/gm2_finals.mp4` | gm2_20M–gm1_20M 0:2 (both Timeout), ppo2070–gm2_20M 0:2 (Timeout) |

Each has a `*_sheets/` folder with 4×4 contact sheets (one frame / 2 s) and `track.csv`. Record any pair:
`GameMindEval.exe -screen-width 1280 -screen-height 720 -screen-fullscreen 0 -evalCells 1 -evalTrack -evalVideo <frames> -evalJobs <jobs.txt "tag;A;B"> -evalOut <dir>` then `bash GameMind2026/scripts/eval_video.sh <frames> <out.mp4>`. `-evalWatch` = live window, no recording.

## F. Reproduce

```
GameMind2026/scripts/eval_tournament.py rr <jobs>             # round robin + external jobs
GameMind2026/scripts/eval_tournament.py det <rr_dirs> <jobs>   # Top-4 stoch vs det
GameMind2026/scripts/eval_tournament.py report rr_0,rr_1,rr_2,rr_3 det_0,det_1,det_2,det_3 out.md
GameMind2026/scripts/eval_tournament.py track det_0,det_1,det_2,det_3
```
Raw data: `Dist/EvalRuns/{rr_*,det_*,vid*}/{rounds,matches,track}.csv`.

## Cleanup before submission
Delete `Assets/_EvalTemp/` (+ `.meta`) and `Assets/Editor/OurTeamTournament.cs` references to `EvalRunner` (the editor script won't compile without it). Remove `DemoDriver`/`DemonstrationRecorder` (already absent on TriShield).

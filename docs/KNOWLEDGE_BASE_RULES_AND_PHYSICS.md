# AI Jam GameMind 2026: Rules and Physics Knowledge Base

Audit date: 2026-11-28 (synced to `origin/master` commit `930882f` (16:34 CET); rule commits `7f22b05` 15:33, `f11c22a` 15:59, `680f5ee` 16:20, `0a0ba98` 16:29; previous audits `dd104c5`, `792fa17`). Official Unity project: `D:\GameMindCore\gamemind\AI-JAM-2025-master` (paths below are relative to its `Assets/` unless they start with `README` or `ProjectSettings`).

Every number here was read from code or prefabs unless marked **estimate** or **unverified**.

## 0. Current Repo State & Organizer Notes (`dd104c5` validator patch)

| Topic | Verified Repo State (`dd104c5`) | Binding Competition Note |
|---|---|---|
| **`930882f` rule set (2026-11-28 15:33–16:34)** | `RobotValidator.cs:328-341,393-414`, `BoxSlack 0.0005`; `ValidationRules.asset:51,82-83`: `MaxBatteryOverlap 0.001`, `MaxBumperWheelOverlap 0.05`, Wheels `SideShiftMetres 0.05`; `README.en.md:526-544` | **ERRORS:** (1) no point of a bumper may lie behind `body_shape` AABB min Z (+0.5 mm slack); the rear belongs to `ButtMarker`. (2) No part (incl. wheels) may overlap the battery > 1 mm. (3) Bumper ≤ 5 cm into a wheel set (the `dd104c5` "unlimited" is gone). (4) Wheels may shift ±5 cm in X (towards the body max 2 cm extra overlap). (5) `ButtMarker` keeps template rotation, no X shift; Y free, Z within touch rules; `MarkerHitPoint` centre behind body min Z. Our `Bot_v1_TriShield` flanks were moved +5.79 cm forward / 3 cm inward / −0.4 cm down (`Assets/Editor/OurTeam930.cs`, backup `D:\GameMindCore\Dist\backups\pre930\`); finalists pass 0/0. |
| **"Bounding Box" object (Discord, petosykora 16:54)** | template child `Bounding Box` (visual only, no colliders; `README.en.md:235`) | Last year's overall size limit; **may be disabled** (ours is disabled). Unrelated to the rear rule, which uses the `body_shape` collider AABB. |
| **Mass properties** | root `Rigidbody` `m_Mass 10`, `m_ImplicitCom 1`, `m_ImplicitTensor 1` | COM and inertia are computed from colliders: **moving/resizing bumpers changes handling** (930 fix: COM +2.9 cm forward, yaw inertia −17 %). Retrain after geometry changes. |
| **`dd104c5` / `7f6a51b` validator patch** | `ValidationRules.cs`: field `MaxWheelBumperPenetration` **removed**, new `ScaleTolerancePercentY`, new `MoveLimit.FixedPosition`; `ValidationRules.asset`: Bumpers `Move: Free (0)`, Wheels `Move: FixedPosition (3)`, Arm `ScaleTolerancePercentY: 50`; `RobotValidator.cs`: new `CheckCameraMount` + `CheckRearMarker`, `ButtMarker` `lockPose: false` | Bumpers move/rotate/mirror **freely** and **may overlap the wheels**; wheels may be **rotated** (not moved); arm/weapon Y (length) **±50 %**; camera model must touch body/bumper (≤ 2 mm); ButtMarker rules (2.4). Our editor code no longer references `MaxWheelBumperPenetration` (compiles 0 errors). |
| Bumper count & `MaxUses` | `Validation/ValidationRules.asset:53-63`: `Max: 3`, `Move: Free` (since `dd104c5`; was `PercentOfSize 25%`), `Bumper_Shape1` & `Bumper_Shape2` both `MaxUses: 3`; `README.en.md:503` | **Confirmed: 3 bumpers available, same shape allowed multiple times.** Free rotation/placement within validator rules as long as validator passes with 0 errors and neither body nor battery is completely covered (probe checks pass). |
| Part placement tolerances | `ValidationRules.asset` + `RobotValidator.cs:158-220` + `README.en.md:514-528` | Strict per-part Resize / Move / Rotate limits (see Section 2.1). |
| Flip threshold | `Scripts/AgentScripts/RobotAgent.cs:226`: `FlippedBelow = 0.4f` (~66.4° tilt) | **Already live in code (`0.4f`).** |
| Prefab & Arena Tags | **FIXED in `792fa17`:** `MarkerHitPoint` & `ButtMarker` = `ButtTag`; `NeutralArena` & `Environment (0, 0)` solid ground/walls = `Arena`; `Environment (0, 0)` root = `Environment`; Base Shapes parts/colliders/views = `RobotBody`, `RobotBattery`, `RobotBumper`, `RobotWheels`, `RobotArm` (`README.en.md:211`). | **All tags live & working (`ButtSensor` + `ProximityRays` wall `type 1`). Do NOT alter part/arena/marker tags.** |
| `Observation Stacks` & `Decision Period` | Not checked by `RobotValidator.cs` | **Officially allowed to change!** (e.g., `StackedVectors = 3`, camera `ObservationStacks = 2`, `DecisionPeriod = 2`). Note: custom stacks invalidate `Assets/Demonstrations/RamEnemy` (stack=1), so record fresh demos with `DemoDriver` if using BC. |
| Validation UI & `Body_Shape3` | `TeamValidation.cs` supports **Validate robot only**; `Body_Shape3` + wheel `DefaultOverlap` bug fixed | Both features live in repo. |
| Cloud training | n/a | **Allowed** |
| Custom scripts | `RobotValidator.cs:372-378`, `ArenaValidator.cs:91-96`, `README.en.md:577,584` | **Robot:** keep **0 warnings / 0 custom scripts** (any physics/HP/rule script = DQ). **Home Arena:** trigger-based trap/buff scripts are **officially intended** and emit human-review warnings. |

Team bar: **Robot** prefab must pass `Validation.unity` with **0 errors and 0 warnings**. **Home Arena** must pass with **0 errors** (only benign human-reviewed trap/buff trigger script warnings, if used).

## 1. Versions and scenes

- Unity `6000.6.6f1`, `com.unity.ml-agents` `4.1.0` (`Packages/manifest.json:9`), Python `3.10.12`, `mlagents` `1.1.0`.
- PyTorch: README recommends `2.2.2+cu121`, **however local RTX 5070 (Blackwell `sm_120`) requires `torch==2.8.0` CUDA `cu128` locally** (`cu121` fails on `sm_120`; `.onnx` export from `mlagents==1.1.0` is verified compatible with Unity `4.1.0`).
- Scenes: `Scenes/ConstructionScene`, `Scenes/ArenaScene`, `Scenes/TrainingScene`, `Validation/Validation.unity`, `Turnaj/Turnaj.unity`.
- Fixed timestep `0.02 s`, maximum allowed timestep `0.333 s` (`ProjectSettings/TimeManager.asset`). Gravity `−9.81`, `6` solver iterations, contact offset `0.01`, `queriesHitTriggers: 1` (`ProjectSettings/DynamicsManager.asset`).

## 2. Robot construction rules

### 2.1 Parts & Per-Part Tolerances (`README.en.md 6.2.2`, `ValidationRules.asset`, `RobotValidator.cs:158-220`)

| Group (collider) | Prefabs | Count (`MaxUses`) | Resize | Move (relative to prefab pose) | Rotate | HP weight |
|---|---|---|---|---|---|---|
| Body (`body_shape`) | `Body_Shape1/2/3` | 1 (`1`) | **±25 %** | **None (`Fixed`)** | **None (`Fixed`)** | 1.0 (`BodyComponent.cs:20`) |
| Battery (`battery_shape`) | inside Body | 1 | **0 % (`None`)** | **±5 cm per axis** (`BatteryMoveMetres: 0.05`) | **None** | shares Body part (min HP) |
| Wheel sets (`wheels_shape`) | `Wheels_Shape1/2/3` | 2 (`2`) | **±25 %** | **±5 cm X only** (`FixedPosition`, `SideShiftMetres 0.05`, `680f5ee`) | **Any** (since `dd104c5`) | 0.8 each (`WheelComponent.cs:11`) |
| Bumpers (`bumper_shape`) | `Bumper_Shape1/2` | **0–3 (`3`)** | **±25 %** | **Free** (must touch body; **no point behind `body_shape` min Z**; ≤ 5 cm into wheels; must not overlap battery) | **Any** (mirroring OK; **none on back**) | 0.5 each (`BumperComponent.cs:11`) |
| Arm (`arm_armbase_shape`, `arm_weapon_shape`) | `Arm_Shape1/2` | 1 (`1`) | **Y (length) ±50 %, X/Z ±25 %** (`ScaleTolerancePercentY: 50`) | **Free** (must touch body; weapon touches armbase) | **Free** | 0.1 (`ArmComponent.cs:36`) |

Total weight W = 2.7 + 0.5 × bumpers: 2.7, 3.2, 3.7, 4.2 for 0, 1, 2, 3 bumpers.

**Critical `body_shape` vs `battery_shape` rule (`RobotValidator.cs:158-165`):** Size is measured relative to the robot root (`ScaleIn`). Because `battery_shape` has **0 %** scale tolerance, **never scale down the parent `Body_Shape` GameObject** — instead scale only the `body_shape` child collider + its `RobotView` copy (keep `Body_Shape` and `battery_shape` at root-relative scale `1.0`).

**Bumper placement (`dd104c5` + `930882f`):** `Move: Free` — any position, rotation and mirroring, limited by attachment (touches the body), no point behind `body_shape` min Z, ≤ 5 cm into wheels, no battery overlap, "not hidden inside another part". The old ±25 %-of-own-size shift (`PercentOfSize`) is gone. **Wheels:** `FixedPosition` — ±5 cm in X (`SideShiftMetres`), Y/Z locked (≤ `FixedOffset`), rotation free. **Arm:** size per collider axis, Y = length ±50 %, X/Z ±25 % (`AxisTolerance`).

### 2.2 Structure (`RobotValidator.cs:65-102`, `README.en.md:505-509`)

- Body is a direct child of the robot root (`Body_Shape`). Arm and bumpers must be under the body (at any depth).
- Exactly one `Wheels Left` and one `Wheels Right` container, each holding one wheel part and two `WheelCollider`s. They may stay directly under the root (template default) or move under the body (`RobotValidator.cs:77-79`). Wheel part must still touch the body.
- Parts are identified by collider mesh, not by name. Renaming does not bypass anything.
- Root scale must be `(1, 1, 1)` (:54).

### 2.3 Colliders (`RobotValidator.cs:105-169`)

- Every enabled non-wheel collider must belong to a provided part, the `ButtMarker`, or a sensor. Anything else is an Error (:121-127).
- Sensors are fixed: size within 0.1 %, internal pose within 0.002 m and 0.5°. `ButtMarker` (since `dd104c5`, `lockPose: false`): size within 0.1 %, but its colliders may be moved; placement is checked by `CheckRearMarker` (2.4).
- Enabled state, trigger flag, physic material, `CollisionZoneBehaviour` and the zone keyword in the object name must match the prefab.

### 2.4 Attachment (`RobotValidator.cs:296-330`)

- Every non-body part must penetrate a body collider (including `battery_shape`) by ≥ 0.0001 m.
- The weapon must touch the armbase; only armbase colliders count for the arm's body contact.
- Wheel overlap check (`RobotValidator.cs:316-327`) subtracts `PartCatalog.DefaultOverlap` first: only **extra** overlap beyond the original prefab layout counts (max `+0.02 m` into body). `dd104c5` removed `MaxWheelBumperPenetration`; **`f11c22a` re-added a limit as `MaxBumperWheelOverlap = 0.05` (bumper ≤ 5 cm into a wheel set)**, plus `MaxBatteryOverlap = 0.001` (nothing may cover the battery) and the rear-edge check (`RobotValidator.cs:332-334`).
- **Camera mount (`CheckCameraMount`, `dd104c5`):** for each `Camera` tagged `RobotCamera`, at least one vertex of its model meshes (`MeshFilter`s under the camera, the template `Cylinder` on `ConstructionView`) must be ≤ **2 mm** (`CameraTouch = 0.002`) from a solid body (incl. battery) or bumper collider (`ClosestPoint`). No model → the camera position itself must be that close. Arm/wheels do not count. Keep the model at the lens (template local `(0, -2.12, 0)`); a model detached from the lens is a human-review red flag.
- **Rear marker (`CheckRearMarker`, `dd104c5`):** `ButtMarker/Cylinder` must penetrate a body collider by ≥ `MinAttachmentPenetration` (0.1 mm) and `MarkerHitPoint` by ≥ 0.1 mm; `MarkerHitPoint` must not penetrate **any other** solid non-wheel collider (so the opponent's Butt sensor can see it).
- Code sets **no depth limit** for bumper or arm overlap with the body. **"Bumper on the back" is now a code check (`930882f`):** behind body min Z by > 0.5 mm = Error.

### 2.5 Locked physics (`RobotValidator.cs:172-238`, relative tolerance 0.0001)

| Object | Locked values |
|---|---|
| Root Rigidbody | mass 10, linear damping 0, angular damping 0.05, gravity on, constraints 0, automatic centre of mass and inertia flags on, stored `m_CenterOfMass` (0,0,0) |
| Arm Rigidbody | mass 1, damping 0 / 0.05, explicit centre of mass (0, 0.25, 0.05) |
| Arm HingeJoint | axis (1,0,0), spring 5, damper 0, target 70, motor target velocity −65, motor force 50, limits 0–90, `useSpring`/`useMotor`/`useLimits` flags |
| 4 WheelColliders | radius 0.09, mass 1, damping rate 0.5, suspension distance 0.005, spring 350, damper 45, target 0.5, force app point 0.02, forward friction (0.2, 1, 0.4, 0.5, stiffness 1.2), sideways friction (0.6, 1, 0.8, 0.75, stiffness 1.5), enabled |

Extra Rigidbody or Joint is an Error.

Not checked by code but locked by README 6.2.4 (:509-515): WheelCollider position. Do not move the wheel containers relative to the template.

The automatic centre of mass is computed from collider placement, so part layout shifts it legally.

### 2.6 Agent and vision

- `BehaviorParameters`: name `RobotAgent` (template ships with `My Behavior`, which fails), model assigned, `VectorObservationSize` 10 (`RobotValidator.cs:56-61`). `StackedVectors`, camera `ObservationStacks`, and `DecisionRequester.DecisionPeriod` are officially **allowed to change** (confirmed by organizers on Nov 27).
- `wheels_shape` is purely a damage-zone `MeshCollider` (`WheelCollider` controls traction independently), so shrinking `wheels_shape` + `body_shape` to −25 % is baseline optimization expected from top competitors.
- `Arm_Shape1/2` (`arm_armbase_shape` & `arm_weapon_shape`) is the **only** part group with `Move: Free` and `Rotate: Free`, and `arm vs arm` deals **0 damage** (no `CollisionForwarder` on arm Rigidbody) — ideal for a forward-extended long-reach overhead hammer / anti-hammer shield.
- Camera: Warning if the `RobotCamera` culling mask is not RobotView only. FOV and resolution are not checked; README 6.2.5.4 says aim is free. **Since `dd104c5` the camera model must touch the body or a bumper (≤ 2 mm, see 2.4)** — it must not hang in the air or sit on the arm/wheels.
- Every RobotView renderer on the robot must be a part's own agent-view copy with the palette material (:285-308).
- Palette seen by the agent camera: black background (floor and walls too), white robot parts, **blue battery**, red trap, green buff.

### 2.7 Warning sources (all of them)

| # | Source | Trigger |
|---|---|---|
| 1 | `RobotValidator.cs:281-282` | camera culling mask ≠ RobotView only |
| 2 | `RobotValidator.cs:316-317` | any custom script on the robot (includes `DemoDriver`; ML-Agents and UnityEngine components are exempt) |
| 3 | `ArenaValidator.cs:94-95` | any custom script in the arena other than `SpawnPoint` and `ArenaViewAngle` |
| 4 | `ValidationRunner.cs:211-213` | test match "Enemy rams": no zone took damage |
| 5 | `ValidationRunner.cs:308-309` | test match "Body hit" / "Battery hit": zone not reachable from any of 7 probe directions (up, forward, back, right, left, up+forward, up−forward) |

A UnityEngine component such as `ConstantForce` raises no warning but changes physics, so it is a disqualification under the organizer rule.

## 3. Arena rules (`Validation/Engine/ArenaValidator.cs`)

- Root at origin, scale 1 (:23-24).
- Exactly one Home and one Guest `SpawnPoint`; height ≤ 0.3; Guest at −Home within 0.05 m; Guest yaw = Home yaw + 180° within 2° (:27-43). Distance from centre and the shared heading are free.
- Every solid collider must equal the neutral arena's (position 0.005, rotation 0.5°, scale 0.001); none extra, none missing (:47-60).
- No Rigidbody with solid colliders, no `RobotAgent` (:61-64).
- RobotView renderers: palette materials only; black, white and blue are Errors; red and green only on or inside a trigger (:67-88).
- Traps and buffs are team scripts on triggers, so each one emits a human-review `Warning` in `ArenaValidator.cs:91-95` — this is **officially allowed and intended** (`README.en.md:584`), unlike scripts on the robot prefab where our bar is 0 warnings. If you prefer 0 warnings even on the arena, use no scripted triggers.

### 3a. Our home arena (`Assets/OurTeam/OurHomeArena.prefab`, 2026-11-28)

- Copy of `NeutralArena` + `ArenaTacticalSystem` (root). ArenaCheck **0 errors, 1 expected human-review warning**. Built and checked by `Assets/Editor/OurTeamHomeArena.cs` (`Batch`).
- **Organizer ruling (2026-11-28 evening, binding):** "musia to byť kocky o veľkosti 0.2 0.2 0.2" — every trap and bonus is a **0.2 × 0.2 × 0.2 cube**; "môžu sa hýbať ale nie cielene na robota" — traps may move, but **never toward a robot** (no robot position/velocity may drive trap motion). Predictive mines and floor discs are therefore gone (backup of the old version: `Dist/backups/pre_cubes`).
- **Current layout (cubes, `Cube.fbx` + `BoxCollider` size 1 trigger, localScale 0.2, y = floor + 0.10 = 0.1019; RobotView, palette materials; `SpectatorView` child cube on Default):**
  - 4 red traps (tag `Trap`, required since `eb9bb13`; the proximity ray maps `Trap` to type 0 like Untagged, so observations are unchanged), blind patrol `x = startX·cos(ω·patrolTime)`, z fixed: `Trap_Gate_A/B` start (∓0.65, ∓0.48), ω 2.0; `Trap_Inner_A/B` start (±0.55, ∓0.14), ω 2.6. Centrally symmetric at every instant. `patrolTime` resets to 0 with each new round (full-HP respawn) and pauses while all robots are kinematic (countdown / round over).
  - Hit = `Physics.OverlapBox` of exactly the cube (half extents 0.10, triggers ignored), only while the cube's collider is enabled; fixed **−0.28 raw HP** on every zone (−35 % of the bar), 3.5 s trap immunity per robot.
  - 2 green bonuses (tag `Bonus`, static): `Bonus_Left/Right` (∓1.20, 0). +0.16 HP to a damaged robot, hidden (y −5) 0.2 s after use, back after 6 s.
  - **Mandatory reward (`eb9bb13`, README 2.2 / 6.3):** every trap/bonus script must reward the robot: trap −0.02…−0.1 on entry, bonus +0.02…+0.1, never per step, total per episode ≤ ±0.25 (time win = 0.5, KO = 1). Ours: `Reward()` gives −0.05 per trap hit and +0.05 per bonus pick-up, clamped per robot and episode to ±0.25. Organizer example: `Assets/Scripts/HelperScripts/TrapBonusReward.cs`. Training-only `ArenaTrainingShaper` adds its own −0.20 / +0.5·HP on top (separate budget).
  - `TournamentManager` events (`4936420`): `OnRoundBegin` (Space, robots frozen), `OnFightStarted` (release), `OnBreak` (W×2). We subscribe `OnRoundBegin` → `ResetArena` (cubes home, `patrolTime` 0); training/validation scenes have no manager, the respawn-based reset covers them.
  - ArenaCheck 0 errors / 1 warning (`ArenaTacticalSystem` human review), CheckArena 0 problems (rebuilt on `4936420`; backup `Dist/backups/pre_eb9bb13`).
  - The 0.2 m cubes reach above the proximity rays (0.125 m), so the rays see them again; at t = 0 all four are at |x| ≥ 0.55, off the Home↔Guest axis.
- *(Superseded)* 3 mines `Trap_Center` + predictive `Trap_Pred_A/B` and floor-disc triggers; the measurements below were taken on those.
- Spectator copies on layer Default (`SpectatorView`, semi-transparent URP Unlit, `Assets/OurTeam/ArenaFX/`).
- **Rounds on it:** `MatchRules.ArenaForRound` R1 = TeamA's home, R2 = TeamB's home, R3+ neutral, so we see it in exactly one round per match.
- *(Superseded)* **Triggers were flat floor discs** (0.04 m thick, top 0.042 m above the floor; `GM_TRAP_DISC_H`, default 0.04).
  - `ProximitySensorRay` raycasts query triggers and start 0.125 m above the floor. The first version used 0.20 m tall trigger cylinders, and the centre mine sat exactly on the Home↔Guest axis, so it hid the opponent from both robots' front rays.
  - Result: s2gm1_det vs gm2_20M stood still on their spawns for 6/6 rounds (HP 1.00/1.00, `Dist/EvalRuns/vid930`).
  - With the discs, the rays see our arena exactly like the neutral one; only the camera sees the red/green discs.
  - The damage volume is a separate `OverlapCapsule` (`DetectCenterY` 0.10, unchanged); relocated predictive mines keep the disc height.
- **Measured, first version with 0.20 m cylinders (`Dist/EvalRuns/home930`, 930 geometry):**

  | Model | Home rounds won | Trap HP taken per round | Trap HP dealt to the opponent per round |
  |---|---|---|---|
  | gm2_20M | 7/9 | 0.11 | 0.60 |
  | s2gm2_11.0M | 5/9 | 0.29 | 0.73 |
  | ppo2070_26.5M | 6/8 | 0.51 | 0.51 |

  ppo2070 is an aggressive rammer and drives through the mines (self-harm).
- **Measured with the floor discs (`Dist/EvalRuns/home930L`, same jobs):**

  | Model | Home rounds won | Trap HP taken per round | Trap HP dealt per round |
  |---|---|---|---|
  | gm2_20M | 6/10 | 0.27 | 0.47 |
  | s2gm2_11.0M | 8/8 | 0.33 | 0.61 |
  | ppo2070_26.5M | 6/8 | 0.38 | 0.59 |
  | s2gm1_det | 3/5 | 0.16 | 0.33 |

  Total for the three common models: 18/26 → 20/26. The spawn freeze between our own models is mostly gone (1 frozen draw in 6).
- **Pooled over 2 repeats** (`home930`+`rep_H` vs `home930L`+`rep_L`, identical jobs, home rounds only; `GameMind2026/scripts/home_report.py`):

  | Model | Tall: won | Tall: taken / dealt | Discs: won | Discs: taken / dealt |
  |---|---|---|---|---|
  | gm2_20M | 14/24 (8 draws) | 0.08 / 0.45 | 12/20 (0 draws) | 0.27 / 0.47 |
  | ppo2070_26.5M | 12/16 | 0.51 / 0.51 | 12/16 | 0.38 / 0.59 |
  | s2gm1_10.9M_det | 2/8 (6 draws) | 0 / 0.07 | 6/10 (2 draws) | 0.16 / 0.33 |
  | s2gm2_11.0M | 11/17 | 0.29 / 0.71 | 16/16 | 0.33 / 0.61 |
  | **Total** | **39/65 = 60 %, 15 draws** | | **46/62 = 74 %, 2 draws** | |

  Decision: keep the floor discs. Remaining cost is self-harm (0.16–0.38 HP per home round from our own mines). Stage 3b (`s3h_gm1_930`) is meant to teach camera-based avoidance.
- **Training-only helpers** (scene objects only, never on robot/arena prefabs; `Assets/OurTeam/BuildScenes/`):
  - `HomeArenaMixer` puts our arena into Environment 2A/2B only (2 of 5 envs).
  - `RealSpawnTrainingHelper` uses 75 % real Home/Guest spawns (50/50 swap) and 25 % random ring spawns ≥ 0.55 m from the traps' start positions and outside the patrol band |x| < 0.80, |z| < 0.62 (`ArenaTacticalSystem.InPatrolBand`). `neutralVirtualSpawns` adds Home/Guest markers (0, 0, ∓1.2) to neutral environments.
  - `ArenaTrainingShaper` gives −0.20 per mine hit and +0.5 × healed HP, capped to [−0.6, +0.4] per episode. It is active only with a connected trainer and adds the `Arena/*` stats.
  - Scene `Training_Linux_S3H_AntiClinch`. Deploy with `OurTeamBuilder.BatchDeployS3H`.
- Neutral arena: spawns at z = ∓1.2 m (`Turnaj/Prefabs/NeutralArena.prefab`).

## 4. Damage and HP

### 4.1 Per-hit formula (`Scripts/AgentScripts/CollisionZoneBehaviour.cs:81-113`)

```
F            = collision.impulse.magnitude / fixedDeltaTime / 100000     (= impulse / 2000)
robot vs robot:  F = max(F, 0.0001)
arena / marker:  no floor; F <= 0 does nothing
damage taken = min( (attacker.damageOfZone / own.resistanceOfZone) * F , own zone HP )
vs arena     = min( (1 / own.resistanceOfZone) * F , own zone HP )
```

- Damage fires only on `OnCollisionEnter` (`CollisionForwarder.cs:15-22`). Pushing deals nothing.
- Each collider pair resolves once per physics step. The collision's total impulse is applied to every collider pair in its contact list.
- A zone at 0 HP takes nothing more but **still deals full damage**.
- Zone HP range 0–1. Arm prefabs carry no `CollisionForwarder`: arm vs arm and arm vs arena do nothing, arm vs enemy body/bumper/wheel does.

### 4.2 Zone stats (`CollisionForwarder.cs:39-47`)

| Zone keyword | Damage | Resistance |
|---|---|---|
| body | 1 | 3 |
| battery | 1 | 1 |
| wheels | 5 | 4 |
| armbase | 2 | 3 |
| weapon | 300 | 15 |
| bumper | 1500 | 10 |

Damage multiplier (attacker damage / victim resistance):

| Attacker → victim | battery | body | armbase | wheels | bumper | weapon |
|---|---|---|---|---|---|---|
| bumper | 1500 | 500 | 500 | 375 | 150 | 100 |
| weapon | 300 | 100 | 100 | 75 | 30 | 20 |
| wheels | 5 | 1.67 | 1.67 | 1.25 | 0.5 | 0.33 |
| body / battery | 1 | 0.33 | 0.33 | 0.25 | 0.1 | 0.067 |

**Estimate** (head-on, inelastic, two 10 kg roots, F ≈ 0.0025 × closing speed): a bumper zeroes a battery above ~0.27 m/s, a body above ~0.8 m/s, wheels above ~1.07 m/s, another bumper above ~2.7 m/s. Not measured in Unity.

Zero-impulse touch (F = 0.0001): bumper → battery 0.15, body 0.05, wheels 0.0375, bumper 0.015.

### 4.3 Part HP and death

- Part HP = **minimum** over its zones (`HelperScripts/ExtensionMethod.cs`). The body part owns both `body_shape` and `battery_shape`, so a zeroed battery zeroes the whole body part.
- Robot HP = Σ(part HP × weight) / Σ(weight). Death at ≤ 0.2 (`RobotAgent.cs:314-321`).
- HP bar = clamp01((HP − 0.2) / 0.8) (`Turnaj/Scripts/MatchRules.cs:21-23`).

Bar lost when one part is zeroed:

| Bumpers on victim | Body | One wheel set | One bumper | Arm |
|---|---|---|---|---|
| 0 (W 2.7) | 46.3 % | 37.0 % | n/a | 4.6 % |
| 2 (W 3.7) | 33.8 % | 27.0 % | 16.9 % | 3.4 % |
| 3 (W 4.2) | 29.8 % | 23.8 % | 14.9 % | 3.0 % |

Parts that must be zeroed for a knockout by hits alone: body + both wheel sets (0–1 bumper), plus 1 bumper (2 bumpers), plus 2 bumpers (3 bumpers).

### 4.4 Fall and flip (`RobotAgent.cs:225-276`, checked in `Update`)

| Event | Condition | Cost | Bar cost |
|---|---|---|---|
| Fall | `localPosition.y < -1` | −0.3 on every zone | 37.5 % |
| Flip | up·worldUp below threshold (0.4 patched) | −0.2 on every zone | 25 % |

- Knockout combinations (float32-checked): 3 falls; 2 falls + 1 flip; 5 flips. Four flips leave 0.20000005, which is not ≤ 0.2.
- After either event the robot respawns synchronously at its marker (tournament) or a random spot (training).
- Wall hits cost HP at (1 / resistance) × F: small (about 0.003–0.009 per full-speed hit, **estimate**), no reward or penalty in training.

## 5. Match rules (`Turnaj/Scripts/MatchRules.cs`, `TournamentManager.cs`)

- Best of 3. Round 1 in team A's arena, round 2 in team B's, round 3 in the neutral arena. Team A is Home in rounds 1 and 3.
- Round length 90 s. `Time.timeScale = 1`. Robots forced to Inference Only and RobotView-only camera. The `DecisionRequester` stays on in the tournament (the validation test match removes it).
- Timeout: compare `RoundToInt(bar × 100)`. Higher integer wins. `RoundToInt` rounds .5 to even.
- Equal integers: rounds 1–2 are replayed; round 3 goes to sudden death.
- Sudden death (`TournamentManager.cs:326-354`): HP is not reset. The first robot damaged by the opponent loses; if both are damaged in the same frame, the larger HP loss loses; equal losses resolve by dictionary order. A fall or flip loses at once. Wall and floor damage do not count.
- Respawn: at the robot's own marker, mirrored through the centre if the opponent is within 0.5 m.
- Referee separator: one velocity kick of 2.5 m/s with 0.8 lift, 1 s cooldown. No damage by itself.
- League points: 2:0 = 3, 2:1 = 2, 1:2 = 1, 0:2 = 0.
- Flawless: winner's bar above 51 %.

## 6. Action and observation specification

### 6.1 Actions (`RobotAgent.cs:434-484`, `RobotComponentScripts/RobotMovement.cs`)

| Index | Type | Meaning |
|---|---|---|
| continuous 0 | [−1, 1] | left track |
| continuous 1 | [−1, 1] | right track |
| discrete 0 | {0, 1} | 1 = arm motor on (spring enabled on first use), 0 = motor off |

Track control law, per physics step:

```
torque = clamp(torque + 7.5 * action, -25, 25)        (RobotMovement.cs:109-118)
then decays toward 0 by 0.5 per FixedUpdate          (RobotMovement.cs:62-79)
```

- Actions below |0.067| never build torque. Full command reaches ±25 in 4 steps (0.08 s).
- `DecisionPeriod` 5 with `TakeActionsBetweenDecisions` on: a decision every 0.1 s, repeated each step.
- Heuristic mode uses a different law: torque = input × 25 directly (:134-139).

### 6.2 Vector observations (size 10, `RobotAgent.cs:488-519`)

| Index | Value |
|---|---|
| 0 | enemy distance / 4, clamped 0–1 |
| 1 | enemy local x / 4, clamped ±1 |
| 2 | enemy local z / 4, clamped ±1 |
| 3–9 | `sensors[0..6].SensorValue`, 0 if the slot is empty |

All 7 sensor slots are read (`ISensor.ObservationSize()` returns 10). Which sensors fill the slots is not checked by the validator.

Available sensors: forward speed, sideways speed (raw m/s), azimuth to target (normalised from ±180°), per-part damage (raw HP), arm angle (normalised from ±85°), proximity + ray type, butt sensor.

- Proximity rays (`ProximitySensorRay.cs`): 7 rays in the horizontal plane, Long = 2.5 m at 7.5° spacing, Wide = 0.7 m at 23.3° spacing. Output is the nearest distance / range, plus one type (`1` Arena wall/floor, `2` enemy Robot / RobotArm, `3` Bonus, `0` other/own arm). Rays hit triggers and the robot's own parts; both `NeutralArena` and `Environment (0, 0)` now carry the `Arena` tag (`792fa17`), so walls correctly report type `1`.
- Butt sensor (`ButtSensorComponent.cs:33-44`): 1 when the first solid object on the line to the enemy's marker has tag `ButtTag`. Runs in `Update`.
- Camera: 32 × 32 RGB, one frame, RobotView layer only.

### 6.3 Rewards (`RobotAgent.cs:92-140`, `Scripts/RewardEditor.cs`)

| Reward | Formula | Default slider |
|---|---|---|
| Win / lose by knockout | +1 / −1 | fixed |
| Timeout | ±clamp01(timeoutRF); 0 if HP difference < 0.01 | 0.5 |
| Hit | zone HP removed × hitRF × 0.2, only vs tags `Robot` / `RobotArm` | 0.5 (README :257 says 0.1) |
| Damage taken | −zone HP lost × damageTakenRF × 0.2 | 0 |
| Shaping | value × gain × Δt × slider × 0.003; gains: movement 0.5, facing 0.5, arm 10, enemy distance 1, arena position 1, collision 100 | 0.8, 0.5, 0.5, 0.2, 0.2, 0.7 |

- The hit reward pays per **zone HP**, not weighted HP: zeroing the weapon zone (arm weight 0.1) pays the same as zeroing the body.
- Shaping exists only when a `RewardEditor` is in the scene. The sliders are the only supported steering (README :244). There is no custom-reward hook in the code.

## 7. Training gotchas

1. `Time.deltaTime` inside `OnActionReceived` equals `fixedDeltaTime` (Academy steps from `FixedUpdate`), so `--time-scale` does not skew shaping.
2. Fall, flip and death are checked in `Update`, and body, bumper and wheel HP sensors refresh in `Update`. At high time scale several physics steps run per frame, so these checks are coarser than in the tournament. **Unverified** remedy: keep roughly one physics step per rendered frame.
3. The 90 s training episode limit applies only with a trainer connected (`RobotAgent.cs:143-144`). `MaxStep` is forced to 0 in `Initialize` (:50).
4. Training spawns are random (0.8–1.7 m from centre, random yaw; `AIJamManager.cs:86-108`). The tournament uses the arena markers.
5. A fixed sparring opponent must be set to Inference Only or the trainer takes it over (same behavior name) (README :242).
6. The 2025 robots in `DatabaseOfRobots` use observation size 7. They fail validation and are sparring partners only; their demos and models do not fit a size-10 robot.
7. Demonstrations recorded in Heuristic mode use the direct-torque law, not the policy's integrating law.
8. `konfig.yaml`: PPO, batch 1024, buffer 10240, lr 3e-4, beta 5e-3, 2 × 256, `normalize: true`, time horizon 64, 5e6 steps, `threaded: false`, self-play commented out.
9. Remove `DemoDriver` and `DemonstrationRecorder` before submission. `DemoDriver` raises a warning.
10. The legacy `RobotHierarchyValidator` and `PhysicalOverlapValidator` are not part of the official check (`Validation/TeamValidation.cs:56-65`).

## 8. Open questions for the organizers

*(Resolved on Nov 27: `MarkerHitPoint = Robot` bug will be fixed upstream; 3 bumpers confirmed; free bumper rotation/placement allowed within validator limits as long as parts stay uncovered and 0 errors; `Observation Stacks` and `Decision Period` changes are allowed.)*

1. Is a training-only reward script that lives in the training scene (not on the submitted robot/arena prefab) acceptable, given that only the clean `.onnx` + prefab are submitted?
2. *(Answered 2026-11-28: traps/bonuses must be 0.2 m cubes; traps may move but not targeted at a robot → blind time-based patrol, see §3a.)*
3. *(Resolved on our side, 2026-11-28: the triggers are floor discs below the proximity rays, so they no longer intercept them.)*

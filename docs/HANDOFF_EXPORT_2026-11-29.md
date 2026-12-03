# GameMind 2026 — Полный экспорт контекста и план до сдачи (2026-11-29, 03:15 → 16:00 CET)

> Документ подготовлен для переноса контекста в другой ИИ. Содержит актуальное состояние проекта, облака, префабов, правил валидатора и пошаговый план до официального дедлайна.

---

## 1. Базовая информация и дедлайн
* **Соревнование:** AI Jam: GameMind 2026 (FEIT UNIZA, Žilina).
* **Официальный дедлайн сабмита:** **Воскресенье, 29 ноября 2026, `16:00 CET`** (`15:00 UTC`).
* **Стек:** Unity `6000.6.6f1`, `com.unity.ml-agents` `4.1.0`, Python `3.10.12`, `mlagents` `1.1.0`. Локальный ПК: RTX 5070 (`torch==2.8.0+cu128`).
* **Канонический проект Unity:** `D:\GameMindCore\gamemind\AI-JAM-2025-master` (синхронизирован с `origin/master` до коммита `4936420`).
* **Исполнитель в Unity/GCP (Claude Code):** инструкции в `D:\GameMindCore\CLAUDE.md`, база правил в `D:\GameMindCore\docs\KNOWLEDGE_BASE_RULES_AND_PHYSICS.md`.
* **Хэнд-офф по визуальному скину волка:** `C:\Users\robli\AppData\Local\Temp\handoff_fenrir_skin_2026-11-28.md`.

---

## 2. Что сдаём (Deliverables в `Assets/OurTeam/`)
1. **`Assets/OurTeam/Fenrir_Team.asset`** (`soTeam`): `TeamName = "Fenrir"`, `RobotPrefab = Fenrir_Robot.prefab`, `ArenaPrefab = OurHomeArena.prefab`.
2. **`Assets/OurTeam/Fenrir_Robot.prefab`**:
   * `BehaviorParameters`: `BehaviorName = "RobotAgent"`, `VectorObservationSize = 10` (`StackedVectors = 3`, итого `30`), `CameraSensor = 32×32 RGB` (`CamStacks = 2`), `DecisionPeriod = 2` (`25 Hz`).
   * **ВАЖНО:** Сейчас в `Fenrir_Robot.prefab` временно привязана модель `Assets/_EvalTemp/Models/s3c_1.0M.onnx`. **Перед удалением `Assets/_EvalTemp/` и финальным сабмитом** нужно перенести победившую ночную `.onnx` модель в `Assets/OurTeam/` и назначить её в `Fenrir_Robot.prefab`!
   * Геометрия (Stage 3G + 3H, идентична `Bot_v1_TriShield`):
     * Сенсоры `ProximityRays_FrontWide`, `ProximityRays_FrontLong`, `ButtSensorReciever_Front` в `(-0.015, 0.02, 0.265)` внутри отвала (`0/7` самопересечений на `0..90°`).
     * `RobotCameraSensor` утоплен в правую переднюю бойницу ("как дуло") в `(0.125, 0.085, 0.25)`, `pitch = 6°`, `yaw = 0°` (`CamDist = 0 mm`, 43% внутри брони, `0` своих пикселей на `0°` и `45°`).
     * `arm_weapon_shape` + `visualB`: `yaw = 0°`, `pitch = +25°`.
   * Визуальный скин: `FenrirSkin` на слое `9 (TournamentView)`, `0` коллайдеров, скрыты все 16 `MeshRenderer` слоя `ConstructionView` (включая `Cylinder` камеры, `MeshFilter` сохранены). Скрипт `FenrirSkinDriver.cs` (визуальный, разрешён организаторами 28.11 — даёт ровно `1` ожидаемое предупреждение валидатора на ручную проверку; безскриптовый бэкап `0/0` лежит в `D:\GameMindCore\_tmp_fenrir\backup_scriptless_v1\`).
   * Тренировочные префабы `Bot_v1_TriShield.prefab` и `Bot_v1_TriShield_Team1.prefab` оставлены без скина (`0` warnings) для скорости в облаке.
3. **`Assets/OurTeam/OurHomeArena.prefab`**:
   * Проходит `ArenaCheck`: `0 errors, 1 expected warning` (`ArenaTacticalSystem`), `CheckArena`: `0 problems`.
   * Ловушки (статическая диагональная конфигурация Stage 3H, строго кубы `0.2×0.2×0.2`, тег `Trap`, `BrightRed`, `BoxCollider isTrigger=true`): `Trap_Gate_A (-1.12, +1.12)` и `Trap_Gate_B (+1.12, -1.12)`. Награда за вход `-0.08f` (кап `±0.25f`), урон `-0.28` (`-35%` полоски HP), иммунитет `3.5 s`.
   * Бонусы (кубы `0.2×0.2×0.2`, тег `Bonus`, `BrightGreen`): `Bonus_Left (-1.10, 0)` и `Bonus_Right (+1.10, 0)`, лечение `+0.18`, награда `+0.08f`, кулдаун `5.5 s`.
   * Подписан на `TournamentManager.OnRoundBegin`.
   * **Что осталось по желанию пользователя:** визуальный дизайн арены «Фьорд → Рагнарёк» на слое `Default (0)` без коллайдеров (скалы, 8 монолитов за стойками, 4 цепи, синхронизация фаз по HP `<= 70%` через `ArenaTacticalSystem`, аудио/музыка по `OnFightStarted` и `OnBreak`).

---

## 3. Облачные серверы и текущее ночное обучение (Stage 3H)
* Квота GCP аккаунта: `C4_CPUS = 144`, глобальный лимит **`CPUS_ALL_REGIONS = 97`**.
* `gm-1` **удалена** (модели в `D:\GameMindCore\Dist\Harvest_S3\gm-1` и GCS).
* Работают **2 машины `c4-highcpu-48`** (`48 vCPU / 96 GB RAM` каждая = `96` из `97` возможных ядер) в `europe-west4-a`, проект `tactical-sonar-511116-f3`:
  * **`gm-2` (`34.6.128.169`):** прогон `s3h_sp_gm2` (Self-Play, билд `Linux_S3F_BerserkerSP`, инит `s3_gm2_930_hr`), `--num-envs=15`, `buffer_size=61440`, `batch_size=2048`, `~1000 steps/s`.
  * **`gm-3` (`34.34.34.106`):** прогон `s3h_gauntlet_gm3` (Pure PPO Gauntlet против `Boss_gm2_20M`, `Boss_ppo2070`, `Boss_Panzeres` дома и на нейтралке, билд `Linux_S3F_BerserkerGauntlet`, инит `s3c_cubes`), `--num-envs=15`, `~1300–1380 steps/s`.
* Синхронизация каждые 10 мин (без удаления старых файлов) в `gs://gamemind-ckpts-2026/stage3h/<vm>/`.
* **Важно:** В обоих YAML стоит `max_steps: 40000000` (`40M`). При текущем темпе `gm-3` дойдёт до `40M` около **`08:15 CET`**, а `gm-2` около **`10:45 CET`**.
* В `ArenaTrainingShaper.cs` вшита точная симуляция судьи `TournamentManager.Separate()` (`2.5 m/s` врозь + `0.8 m/s` вверх при `< 1.05m`, `< 0.28 m/s`, суммарная потеря HP `< 0.05` за `3.8s`), гаситель вращения (`|ω| > 1.8`, штраф `-0.015·(|ω|-1.8)`), `wallCap = -1.00f` за `r > 1.45m` и `arenaPos = 0.70`. В `EvalRunner.cs` авто-судья тоже активен (`4.5s`).

---

## 4. Жёсткие запреты (`CLAUDE.md`)
* **НЕ редактировать код организаторов:** `Assets/Scripts`, `Assets/Validation`, `Assets/Turnaj`, `Assets/Prefabs/Base Shapes`, `Robot Agent Template.prefab`, `ValidationRules.asset`.
* **Никакого `--no-graphics` на Linux** (ломает `RobotCameraSensor 32×32`).
* **`threaded: false`** в ML-Agents конфигах.
* Перед сабмитом удалить `Assets/_EvalTemp/` и проверить отсутствие `DemoDriver` / `DemonstrationRecorder`.

---

## 5. План действий на воскресенье, 29 ноября 2026 (до `16:00 CET`)

### 03:15 – 07:30 CET | Ночная визуальная и аудио-полировка (пока облако качает веса до `40M`)
*(Все визуальные изменения делаются строго на слое `Default (0)` или `TournamentView (9)` без коллайдеров — **облачные билды пересобирать и перезапускать НЕ нужно**.)*
1. **Утвердить/дополировать волка `Fenrir`** (если нужно по `handoff_fenrir_skin_2026-11-28.md` и `fenrir_v6_closeups.png`).
2. **Собрать 3D-диораму арены `OurHomeArena.prefab` («Фьорд → Рагнарёк»):**
   * Внешнее скальное кольцо фьорда вокруг восьмиугольника (`r = 2.1..5.5 м`, уходящее вниз) + 8 рунических монолитов строго за 8 угловыми стойками борта (чтобы не перекрывать `FrontCamera` и `WaitingCamera`).
   * Светлый контрастный внутренний пол с тонким руническим кругом (чтобы тёмный Фенрир хорошо читался).
   * Визуал на `Layer 0` поверх ИИ-кубов `Layer 6`: кристаллы/руны для `Trap_Gate_A/B` и `Bonus_Left/Right`, партиклы взрыва/лечения.
   * Синхронная 3-фазная анимация внутри `ArenaTacticalSystem.cs` (`0` новых предупреждений!):
     - `OnRoundBegin`: ледяной фьорд, 4 натянутые цепи.
     - `OnFightStarted`: вспышка 8 жаровен + боевая музыка (`AudioSource`).
     - `HP <= 70%` у любого робота: разрыв цепей, переход рун и лавы в Рагнарёк синхронно с поджогом Фенрира (`FenrirSkinDriver`).
     - `OnBreak` (`W×2` судьи): разряд молнии/звук.
3. **Проверить `ArenaCheck` (`0 errors, 1 warning`) и прогнать быстрый тест в `Turnaj.unity` (`Numpad 1–8`).**

### 07:30 – 08:15 CET | Синхронизация с оргами и сбор утренних чекпоинтов
1. `git fetch origin` в `D:\GameMindCore\gamemind\AI-JAM-2025-master` — проверить, не выкатили ли организаторы утренний патч.
2. Скачать чекпоинты `s3h_sp_gm2` (~`25–30M`) и `s3h_gauntlet_gm3` (~`38–40M`) из `gs://gamemind-ckpts-2026/stage3h/` (с шагом `5M`: `15M, 20M, 25M, 30M, 35M, 40M`).

### 08:15 – 10:00 CET | Большой отборочный турнир + хитбокс-видеоаудит
1. Пересобрать `EvalChicane` (убедиться, что он использует актуальную геометрию и авто-судью `Separate()`).
2. Прогнать **Round-Robin** для кандидатов `s3h` (`stoch` и `_det`) на `OurHomeArena` и `NeutralArena` против:
   * прошлых топов (`gm2_20M`, `ppo2070_26.5M`, `s2gm1_det`);
   * всех внешних ботов (`ext_Panzeres`, `ext_Rumba2`, `ext_Kodzilla`, `ext_Santabumpers`, `ext_GREGORI`, `ext_JobB`).
3. Отрендерить и **посмотреть глазами** короткие хитбокс-видео Топ-2 кандидатов:
   * исчез ли откат в стену после старта/удара;
   * как ведёт себя робот после `Separate()` судьи (`W×2`);
   * бьёт ли молот регулярно в ближнем бою и хватает ли нокаутов.

### 10:00 – 13:00 CET | Финальный снайперский дожим чемпиона (Stage 4)
1. Взять абсолютного лидера утреннего турнира (**Топ-1**) и **Топ-2** заморозить в роли спарринг-босса.
2. На освободившихся мощностях `gm-2` / `gm-3` запустить короткую 2.5–3-часовую доводку (`learning_rate: 5.0e-5`, `beta: 1.0e-4`) против пула: `Топ-1 (клон)` + `Топ-2` + `Panzeres` + `gm2_20M` + `ppo2070` (или локально на RTX 5070 при необходимости).
3. В `13:00 CET` снять финальный срез и провести контрольный матч Топ-1 (новый) vs Топ-1 (утренний) — выбрать объективно лучшую `.onnx` и режим (`DeterministicInference` vs `Stochastic`).

### 13:00 – 14:30 CET | Финальная упаковка, зачистка и полная валидация (Safety Lock за 1.5 часа до дедлайна!)
1. Скопировать победный `.onnx` в `Assets/OurTeam/` (например, `Assets/OurTeam/Fenrir_Model.onnx`).
2. Назначить эту модель в `Assets/OurTeam/Fenrir_Robot.prefab`, проверить `DeterministicInference` и `BehaviorName = "RobotAgent"`.
3. Проверить `Assets/OurTeam/Fenrir_Team.asset` (`TeamName`, `Fenrir_Robot`, `OurHomeArena`).
4. **Удалить `Assets/_EvalTemp/`** (и проверить, что на префабе нет `DemoDriver` / `DemonstrationRecorder`, и ни один ассет в `Assets/OurTeam/` не ссылается на `_EvalTemp` или `Assets/Editor`).
5. Проверить `Validation/Validation.unity` → **`Run validation`** (`Robot`: `0 errors`, `0–1` разрешённое предупреждение `FenrirSkinDriver` [или scriptless `0/0`]; `Arena`: `0 errors, 1 warning`) и **`Run test match`**.
6. Сыграть живой **Bo3 матч в `Assets/Turnaj/Turnaj.unity`** (`Space`, `W×2`, камеры `Numpad 1–8`), проверить звук, смену фаз волка и арены.

### 14:30 – 15:30 CET | Зачистка облака и отправка сабмита
1. Убедиться, что финальные модели и бэкапы сохранены локально.
2. **ОБЯЗАТЕЛЬНО удалить облачные VM, чтобы не списывались кредиты:**
   ```powershell
   gcloud compute instances delete gm-2 gm-3 --zone=europe-west4-a --project=tactical-sonar-511116-f3 --quiet
   ```
3. Зафиксировать/отправить финальный репозиторий/архив организаторам строго до **`16:00 CET`**.


---

## 6. Готовый стартовый промпт для вставки в новый ИИ (скопируй целиком)

```text
Ты перехватываешь роль главного стратега и технического лида нашей команды «Fenrir» на хакатоне AI Jam: GameMind 2026 (дедлайн: сегодня, 29 ноября 2026 в 16:00 CET).

Прочитай прикреплённый контекст-экспорт `D:\GameMindCore\docs\HANDOFF_EXPORT_2026-11-29.md` и правила `D:\GameMindCore\CLAUDE.md` (а также `C:\Users\robli\AppData\Local\Temp\handoff_fenrir_skin_2026-11-28.md` по скину волка).

Ключевая вводная прямо сейчас:
- Облачные машины `gm-2` (Self-Play) и `gm-3` (Gauntlet PPO) на `c4-highcpu-48` (96 потоков суммарно) уже стабильно крутятся в GCP (`stage3h`) и дойдут до лимита 40M шагов утром (~08:15 CET для `gm-3`, ~10:45 CET для `gm-2`).
- Менять боевую геометрию, коллайдеры или перезапускать облако сейчас НЕ нужно.
- Скрипт `FenrirSkinDriver` (и `ArenaTacticalSystem`) визуально управляет сменой фаз; все декоративные элементы и анимации арены строятся строго на слое `Default (0)` без коллайдеров (камеры роботов видят только `Layer 6 RobotView`, а турнирные камеры — всё кроме `Layer 6`).
- Никогда не трогаем код организаторов (`Assets/Scripts`, `Assets/Validation`, `Assets/Turnaj`, `Base Shapes`, `Robot Agent Template.prefab`, `ValidationRules.asset`).

Наша текущая задача до утра — дизайн, 3D-диорама, анимации и звук арены `OurHomeArena.prefab` («Фьорд → Рагнарёк», синхронизированная с HP роботов через `ArenaTacticalSystem`), а с 07:30 CET — сбор утренних чекпоинтов из GCS, отборочный турнир на хитбоксах и финальный дожим модели перед сабмитом в `Assets/OurTeam/`.

Подтверди, что контекст принят, и переходи сразу к следующему шагу по моему запросу.
```

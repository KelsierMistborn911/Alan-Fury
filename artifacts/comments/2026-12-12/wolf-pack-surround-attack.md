# Стая: окружение Акера и Скамиуса, 60 с кружения, по 3 атакующих на цель, «не бить в спину»

2026-12-12 · WerewolfFix · коммита нет. Roslyn: 0 новых ошибок (осталась только известная ProPixelizer cameraDepthTarget). В Play не проверялось.

## Как теперь ведёт себя стая
1. Волки в контакте (lock + CombatRequested) делятся между **Акером** и **Скамиусом**. Новому волку достаётся цель, которую он видит. Если видны обе — та, на кого назначено меньше волков, а при равенстве — ближняя. Скамиуса нет, он мёртв или выключен — все идут на Акера.
2. Назначенная цель «прибивается» в NpcPerception (SetForcedTarget): волк больше не перескакивает на ближайшего игрока. Без контакта 5 с (targetForgetTime) волк цель забывает. Цель умерла или выключилась — откат к ближайшему.
3. **Кружение.** Сначала все только окружают (Surround), каждая группа — своим кольцом вокруг своей цели. Отсчёт 60 с (circleBeforeAttack) начинается, когда **кольцо собралось**: в кольце (ближе preferredDistance + 6 м) стоят min(ringFormedMinWolves = 3, волков в контакте) волков. С первого контакта отсчёт не идёт.
4. Через 60 с — слоты атаки: **до 3 на Акера и до 3 на Скамиуса**, все трое реально бьют (Orbit-слота больше нет). Остальные продолжают кружить.
5. **Жертва напала первой** (ранила волка или замахнулась рядом — Акер или Скамиус) → ProvokedByPrey → слоты сразу, без 60 с. Это работает и вне территории.
6. **Не бьют в спину.** Удар разрешён, только если:
   - волк близко (в зоне Engage);
   - волк во фронтальном конусе цели (AngleFromPlayerGaze ≤ 80°);
   - цель в поле зрения волка (≤ 70° от его взгляда).

   Бонусы «сзади» убраны: укус за ногу со спины, внеочередной удар со спины, накопление сектора за спиной.
7. **Видеть спиной.** В NpcPerception утечки нет: у VAUK и Alfa omnidirectional = 0 и viewHalfAngle = 70, а lock возможен только через CanSeeTarget (дальность + конус + луч). Здесь ничего не менял.

## Территория и кружение
- Снаружи территории без провокации — как раньше: охотник сталкит, остальные идут по делам, кольца нет.
- Внутри территории:
  - None/Watch/Gather: альфа ещё решает, волки следят и не окружают.
  - Drive: волки окружают и кружат 60 с, ударов нет. Игрок ушёл за край — LetGo, кружение сбрасывается.
  - Кружение закончилось, а вердикт всё ещё Drive → стая переводит его в **Fight**, иначе атакующие только теснили бы.
- ProvokedByPrey: внутри территории и для охотников снаружи WantsCombatOnLock сразу даёт бой.
- Сброс кружения и ProvokedByPrey: 5 с без контакта (contactResetTime), вердикт LetGo или возврат в патруль (None).

## Файлы
| Файл | + | − |
|---|---|---|
| VRAGI/Fury/Pack/WerewolfPackManager.cs | 285 | 31 |
| VRAGI/NpcPerception.cs | 38 | 1 |
| VRAGI/Fury/Pack/WerewolfAttackBrain.cs | 34 | 8 |
| VRAGI/Fury/WerewolfBrain.cs | 4 | 2 |

WerewolfSurroundBrain.cs не менял: кольцо и так строится вокруг perception.PlayerPos, то есть теперь вокруг назначенной цели.

## Было → стало
### WerewolfPackManager.cs
- `maxAttackers = 3` (один набор слотов на игрока) → `maxAttackersPerTarget = 3` с `[FormerlySerializedAs("maxAttackers")]`, так что значение из сцен сохраняется. Слотов 2×3: 0–2 — Акер, 3–5 — Скамиус.
- `OrbitSlotIndex`: последний слот был Orbit (обход со спины) → только при `useOrbitSlot = true` (по умолчанию false). Все трое бьют.
- Новые поля:
  - `targetCheckInterval` 0.5;
  - `targetForgetTime` 5;
  - `circleBeforeAttack` 60;
  - `ringFormedMinWolves` 3;
  - `ringFormedSlack` 6;
  - `contactResetTime` 5.
- Новое состояние и API:
  - `AkerTarget`, `SkamiusTarget`;
  - `_targetOf`, `TargetOf(w)`;
  - `ProvokedByPrey`, `CircleElapsed`, `MayStartAttacks`.
- Новые методы:
  - `ResolveTargets` — Акер: первый в реестре без SkamiusBrain; Скамиус: живой активный из SkamiusBrain.All.
  - `PickTargetFor` — сначала видимость, потом меньше назначенных, потом ближе.
  - `TickTargets` — раз в 0.5 с: забыть/назначить, SetForcedTarget, сбор кольца, таймер, Drive→Fight после кружения.
  - `ResetCircle`.
  - `AssignSectorsAround(target)`.
  - `Qualifies(w, target)`, `DistToTargetSqr`, `SlotTarget(slot)`.
- `Qualifies` / `PickBestFree()` / перехват: мерили дистанцию до `player` → `PickBestFree(target)`, кандидат назначен на эту цель, дистанция до **своей** цели.
- `UpdateSlots`: раздавал слоты сразу при контакте → пока `!MayStartAttacks`, слоты пустые (держатели сдают их с причиной «кружение»), все в контакте — в Surround.
- `AssignSectors`: одно кольцо вокруг игрока, ось игрок→альфа → по кольцу на каждую цель, ось цель→альфа. `RebuildOrder` сортирует по углу вокруг своей цели.
- `ReportProvoked(Vector3)`: было «только Fight на территории» → стало `ReportProvoked(Vector3, Transform by = null)`: ставит ProvokedByPrey всегда и сразу пересчитывает слоты, а на территории — ещё и Fight.
- `SetVerdict`: LetGo и None теперь сбрасывают кружение.

### NpcPerception.cs
- Было: каждый кадр перебинд на ближайшего игрока из реестра, видит любого.
- Стало: `SetForcedTarget(t)` / `ClearForcedTarget()` / `ForcedTarget`. Пока цель жива (PlayerResources.IsAlive) и активна, перебинда нет, и TickSenses смотрит только на неё. Цель мертва или выключена — `_forcedTarget = null`, `player = null`, обычный ResolvePlayer.

### WerewolfAttackBrain.cs
- Новые поля «Не бить в спину»:
  - `noBackstab` = true;
  - `frontConeHalfAngle` = 80 (70–90);
  - `wolfAttackHalfAngle` = 70;
  - `attackCloseRange` = 0 (авто = зона Engage).
- `MayAttackNow`: Driving → … → добавлен `FrontGateOpen(dist)`: близко + фронтальный конус цели + цель в поле зрения волка.
- `CanAttackOutOfTurn`: `opportunity || behind` → `opportunity || BehindTarget`, а BehindTarget при noBackstab = false.
- `AttackCostFor`, `StrikeStandPoint`, `TryAttackByDistance` (укус за ногу): `AngleFromPlayerGaze >= specialBehindAngle` → `BehindTarget`. Бонус выключен.
- Таймер сектора для Skittish/Tense (нужно было стоять за спиной или вне конуса оружия) при noBackstab не работает: сектор не блокирует, как у Rage/Aggressive.
- `LooseFlank`: дрейф к спине цели → дрейф к фронту, иначе волк уходил бы туда, откуда бить нельзя.

### WerewolfBrain.cs
- `Provoke`: `ReportProvoked(pos)` только при свежей обиде → `ReportProvoked(pos, perception.player)` каждый раз (флаг стаи мог сброситься).
- `WantsCombatOnLock`: добавлено `if (pack.ProvokedByPrey && (inside || hunter)) return true;`.

## Что проверить в Play
- Лог стаи:
  - «Цель: <волк> → <имя цели>»;
  - «Кольцо собралось: N в кольце…»;
  - через 60 с — «Атака: кружение окончено.» и «Слот атаки i».
- Ударить волка раньше 60 с → «Жертва напала первой» → атака сразу.
- Зайти волку за спину / отвернуться: волк не бьёт, пока не окажется спереди.

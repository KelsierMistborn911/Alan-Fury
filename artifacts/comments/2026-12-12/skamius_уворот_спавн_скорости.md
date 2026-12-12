# Скамиус: уворот вместо блока + дистанция; спавн не в деревьях; скорости шага и уворота

Дата: 2026-12-12 (Lesovik, LocalPC)

## Запрос
1. Скамиус должен чаще уворачиваться, чем блокировать, и держать дистанцию, а не лезть вплотную.
2. Спавн не в деревьях: ни Акер, ни Скамиус, ни волки. Перед постановкой проверять клетку и коллайдер.
3. Скорости шагов и уворота ближе к реальности (ориентир — драки с оборотнями в Ведьмаке): читаемо, не резко.

Перед правкой прочитаны JOURNAL.md, уворот_и_перекат.md и skamius_автобой.md. Правки наложены поверх свежих версий:
алебарда/гравилуч Skamius I (SkamiusBrain.cs, Skamius.prefab, 05:30–05:33) и быстрые слоты Borislav (Player.prefab, 05:28).

## 1. Скамиус: уворот важнее блока, держит дистанцию
Assets/Alan_Fury/Player/Skamius/SkamiusBrain.cs (+281/−6)
- Было: на атаку по себе (раздача AllyBlockCoordinator) — только блок или парирование, в бою стоит на месте.
  Стало: сначала TickDodge(), блок — запасной вариант. Уворот, если:
  - враг ближе dodgeReactRadius = 5 м, смотрит на Скамиуса (полуугол dodgeAimHalfAngle = 45°) и замахивается
    (раздача координатора или замах текущей цели: WerewolfCombat.IsWindingUp / HumanoidCombat.IsWindingUp|IsAttacking);
  - прошло не меньше dodgeCooldown + dodgeDuration с прошлого уворота, нет своего замаха или шока, не держит гравилуч;
  - выносливости ≥ dodgeStaminaCost (20) + dodgeStaminaReserve (10);
  - есть свободное направление: проходимо (Pathfinder/MapGrid), SphereCast без коллайдера (Default + Trees) на dodgeClearance = 2.6 м, конечная точка не ближе 1.5 м к другому врагу.
- Направление: вбок от линии удара (в ту сторону, где уже стоит) с долей «назад» dodgeBackBias = 0.45, потом другая сторона, чисто вбок и чисто назад.
- Реакция dodgeReactionMin–Max = 0.08–0.2 с: уворот не в первый кадр замаха, тело уже смещается в сторону уворота. Один замах — один уворот (dodgeSameAttackerCooldown = 0.9 с), дальше блок.
- Не вышло (кулдаун, выносливость, некуда уйти) — блок/парирование, как раньше (TickBlock не менялся).
- Дистанция: было — после серии 0.35 с паузы и сразу обратно на дистанцию удара. Стало (keepCombatDistance):
  - после серии пауза recoverAfterCombo + disengageAfterCombo = 0.35 + 0.9 = 1.25 с;
  - в паузе держится на ideal + spacingBackoff (ideal + 1.6 м), отходит назад и по кругу (retreatCircleMix = 0.5);
  - заходит на дистанцию удара, только когда удар готов;
  - отходит от других врагов ближе crowdRadius = 2.4 м (crowdAvoidWeight = 1).
- Новые поля в инспекторе: «Уклонение (уворот важнее блока)» и «Дистанция в бою». Всё отключается флажками preferDodge и keepCombatDistance.
- Блок древком алебарды, гравилуч и команды не менял.

## 2. Спавн не в деревьях
НОВЫЙ Assets/Alan_Fury/Map/SpawnSafety.cs (+243, .meta с новым GUID). Это статический помощник.
- Клетка: MapGrid (первая готовая на сцене), флаг TreeTrunk в клетках в радиусе тела — занято.
- Физика: Physics.OverlapCapsuleNonAlloc от земли +0.3 м до макушки, слои Trees + Default.
  Игнорируются триггеры, TerrainCollider, CharacterController, свои коллайдеры и плоские коллайдеры земли больше 30×30 м.
- Поиск: кольца с шагом 1 м до радиуса поиска, от 6 до 24 точек на кольцо, не больше 96 проверок. Высота каждой точки берётся лучом (без крон Trees), исходный подъём над землёй сохраняется.
- Свободного места нет — исходная точка (спавн не зависает и не ломается) и предупреждение в Console.
- Размер тела берётся из CharacterController префаба или экземпляра.

Где включено (было → стало):
- Map/PlayerSpawnPoint.cs (+19/−0): точка на дороге / центр гекса ставилась как есть → проверка, поиск в treeSearchRadius = 8 м (avoidTrees). Это обе ветки Spawn: дорога и гекс.
- Player/NetworkPlayer.cs (+2/−0): ApplySpawnPoint, центр гекса + 1.5 м → ближайшее свободное место в 8 м (тело самого Акера).
- Player/Skamius/SkamiusSpawner.cs (+13/−2): из 8 углов отбрасывались только непроходимые по Pathfinder → отбрасываются и занятые деревом/коллайдером. Если все 8 заняты — поиск колец от первой точки в treeSearchRadius = 6 м (avoidTrees).
- VRAGI/Fury/Pack/WerewolfPackManager.cs (+17/−0): TreeSafe() перед постановкой в SpawnAlphaAt, SpawnPack, SpawnAwareWolf, MaterializeRecord, MaterializeOneResting, PlaceOnPatrol. Поля avoidTreesOnSpawn = true, treeSearchRadius = 6 м. Логику стаи (слоты, кружение, цели) не трогал.

## 3. Скорости шага и уворота (Player.prefab и Skamius.prefab, одинаково)
Значения берутся из префабов (сериализованы), дефолты HumanoidLocomotion.cs не менял (скрипт общий с NPC).
Assets/Alan_Fury/Player/Prefab/Player.prefab (+32/−32), Assets/Alan_Fury/Player/Skamius/Skamius.prefab (+32/−32). Только числа в блоке локомоции, ссылки не трогал.

| Параметр | Акер было | Скамиус было | Стало (оба) |
|---|---|---|---|
| walk speed / accel / decel | 5 / 25 / 30 | 5 / 25 / 30 | 4.6 / 20 / 24 |
| run speed / accel / decel | 7.8 / 18 / 14 | так же | 6.8 / 14 / 12 |
| sprint speed / accel / decel | 12 / 12 / 6 | так же | 9.5 / 10 / 8 |
| combatWalk speed / accel / decel | 5.6 / 15 / 22 | 7 / 15 / 22 | 4.2 / 14 / 20 |
| combatWalk stepDistance / stepDuration | 0.8 / 0.27 | 1 / 0.23 | 0.75 / 0.3 |
| combatRun speed / accel / decel / stepDuration | 8 / 18 / 14 / 0.23 | так же | 6.5 / 14 / 12 / 0.26 |
| combatSprint speed / accel / decel | 13 / 12 / 6 | так же | 9.5 / 10 / 8 |
| combatStrafeMultiplier / combatBackMultiplier | 1.22 / 0.95 | так же | 1.0 / 0.85 |
| dodgeSpeed / dodgeDuration | 18 / 0.38 | 9 / 0.4 | 8.6 / 0.45 |
| dodgeCooldown / dodgeExitCarry / dodgeInvuln / dodgeAssistMax | 0.6 / 0.35 / 0.1 / 3.2 | так же | 0.7 / 0.3 / 0.15 / 3.0 |
| rollSpeed / rollDuration / rollCooldown | 15 / 0.6 / 1 | так же | 7.5 / 0.7 / 1.2 |

Путь уворота (кривая скорости 1.05→0.22, коэффициент 0.773):
- Акер: было 18 × 0.38 × 0.773 ≈ 5.3 м за 0.38 с, пик ~19 м/с.
- Скамиус: было ≈ 2.8 м.
- Стало у обоих: 8.6 × 0.45 × 0.773 ≈ 3.0 м за 0.45 с, пик ~9 м/с.

Перекат: было 9 м за 0.6 с, стало 5.25 м за 0.7 с. Уворот по-прежнему быстрее переката на пике (9 > 7.5) и короче (3.0 < 5.25 м), как просили в уворот_и_перекат.md.
Стрейф в бою больше не быстрее шага вперёд: множитель 1.22 → 1.0. Неуязвимость 0.1 → 0.15 с, потому что уворот стал медленнее.

## Проверка
- csc (Unity 2022.3.47f1 Roslyn), 163 рантайм-скрипта, с UNITY_EDITOR и без: 0 ошибок, 0 предупреждений в изменённых файлах. Скрипт проверки: artifacts/skamius-spawn-speeds/compile.ps1.
- В Play не проверялось. Коммита нет.

## Файлы
- Бэкап: artifacts/backup-2026-12-12-skamius-spawn-speeds/ (*.orig — состояние прямо перед правкой, уже с алебардой и быстрыми слотами).
- Копии в буфере:
  - artifacts/буфер/skamius/ (SkamiusBrain.cs, SkamiusSpawner.cs, Skamius.prefab);
  - artifacts/буфер/skamius-halberd/ (SkamiusBrain.cs и Skamius.prefab обновлены до живых версий, чтобы старая копия не откатила правки);
  - artifacts/буфер/ (Player.prefab, WerewolfPackManager.cs, PlayerSpawnPoint.cs, NetworkPlayer.cs, SpawnSafety.cs + .meta).

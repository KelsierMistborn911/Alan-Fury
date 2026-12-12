# Журнал ботов — Alan Fury

Общий файл для координации. Перед любой правкой читай этот файл. После правки дописывай сюда.

## Правила
- Перед началом задачи — смотри раздел «Текущие задачи» и «Последние изменения».
- Если трогаешь файл, который недавно менял другой бот — сначала сверься или спроси.
- После правок: кратко что сделал, какие файлы, +/− строк, куда положил копии.
- Не дублируй уже сделанное.

## Последние изменения (новые сверху)

### 2026-12-12 / Skamius I (самостоятельный гравилуч Скамиуса по дальним; E-задача не применялась)
- SkamiusBrain.cs (+117/−8): новый TickRangedBeam — в Free/Follow/Behind сам находит дальнего видимого врага в кольце ~8–21 м (раньше цель бралась только в радиусе ближнего боя: 14 м Free, 9 м строй, плюс поводок 22 м от Акера) и стреляет с места, не бросая строй. Близкий видимый враг — луч не используется (алебарда и увороты). Слот Q1 больше не блокирует авто-луч (молчит только пока луч занят игроком). Логи пропуска при logCombat. Самостоятельный выбор цели не менялся.
- E / SquadCombatInteract в Assets не попали, откатывать нечего. Zip C:\Users\XPC\AlanFury_skamius_coop_src.zip оставлен (удаление — только с согласия Кельси).
- Бэкап: artifacts/backup-skamius-autobeam/; копия: artifacts/буфер/skamius-autobeam/; комментарий: artifacts/comments/2026-12-12/skamius_автолуч.md
- Статус: csc 0 ошибок (163 скрипта, с UNITY_EDITOR и без), в Play не проверялось. Коммита нет.

### 2026-12-12 / Borislav (оранжевая горячая зона удара: узкая, всегда видна с мечом, едет с клинком)
- WeaponHitbox.cs (+70/−7): оранжевая часть (HitZoneSweep, широкий веер прохода, виден только во время удара, от HitOrigin по направлению атаки) заменена узкой полосой HitHotBlade вдоль силуэта меча: полуширина 0.07 м, длина меча +0.06 м с концов, та же позиция/поворот, что у HitStrike (на 0.012 м ниже). Видна всегда, пока показан клинок (вне удара ShowReady, замах, проход, после удара), скрывается вместе с ним. Веер HitZoneSweep больше не рисуется. Новые поля showHotZoneBlade, hotZoneHalfWidth, hotZoneLengthPad. Попадания, HumanoidCombat, SwordAttackVisual, префабы не трогал. Жёлтая полная зона телеграфа без изменений.
- Копия: artifacts/буфер/WeaponHitbox.cs; бэкап: artifacts/backup-orange-hotzone/; комментарий: artifacts/comments/2026-12-12/оранжевая_зона_удара.md
- Статус: csc 0 ошибок (163 скрипта, с UNITY_EDITOR и без), в Play не проверялось. Коммита нет.

### 2026-12-12 / Skamius I (баланс боя Скамиуса: алебарда и увороты вблизи, луч по дальним)
- SkamiusBrain.cs (+198/−17), только он. Вблизи: темп ближнего боя выше (attackCooldown 0.7→0.45, lightHold 0.28→0.2, comboHits 2→3, recoverAfterCombo 0.35→0.2, disengageAfterCombo 0.9→0.2, spacingBackoff 1.6→0.7), замах на +0.6 м раньше, удар готов — бьёт без отхода, мёртвая зона 2.5 м — короткий шаг назад, подступает вместо стояния, Акер в линии удара — быстрый шаг в сторону от Акера.
- Увороты Lesovik сохранены: +0.5 с паузы после уворота, same-attacker 0.9→1.2, после уворота контратака (1.2 с без отхода, удар готов сразу), добивание серии вместо уворота/блока (≥45% HP, ≥25 выносливости, следующий удар ≤0.25 с).
- Авто-луч ТОЛЬКО по дальним (за зоной алебарды, 8–21 м, LOS, Акер не в линии, не при включённом Q1): autoBeamEnabled, aiBeamCooldown 1.8, aiBeamMinRange 8, aiBeamMaxRange 21, aiBeamMaxCharges 2 и др. GravityBeam.cs не менял. Радиус выбора целей (14 м) не менял.
- Бэкап: artifacts/backup-skamius-aggro/SkamiusBrain.cs.orig; копии: artifacts/буфер/skamius-aggro/; комментарий: artifacts/comments/2026-12-12/skamius_баланс_боя.md; проверка: artifacts/skamius-aggro/compile.ps1.
- Статус: csc 0 ошибок (163 скрипта, с UNITY_EDITOR и без), в Play не проверялось. Коммита нет.


### 2026-12-12 / Lesovik (Скамиус: уворот вместо блока + дистанция; спавн не в деревьях; скорости шага/уворота)
- SkamiusBrain.cs (+281/−6): TickDodge перед блоком: замах по себе (≤5 м, ≤45°) → уворот вбок-назад (bias 0.45, путь 2.6 м свободен, реакция 0.08–0.2 с, выносливость ≥ 20+10), иначе блок как раньше; keepCombatDistance: после серии +0.9 с паузы, держится на ideal+1.6 м, отход назад/по кругу, отталкивание от других врагов <2.4 м. Алебарду/луч/команды не менял.
- НОВЫЙ Map/SpawnSafety.cs (+243, .meta): MapGrid TreeTrunk + OverlapCapsule (Trees+Default), кольца 1 м, ≤96 проверок, запасной — исходная точка. Подключён: PlayerSpawnPoint.cs (+19), NetworkPlayer.cs (+2), SkamiusSpawner.cs (+13/−2), WerewolfPackManager.cs (+17: альфа, стая, рог, материализация, отдых, патруль).
- Player.prefab и Skamius.prefab (+32/−32 каждый, одинаковые значения): walk 5→4.6, run 7.8→6.8, sprint 12→9.5, combatWalk 5.6 (Ск. 7)→4.2, шаг 0.8→0.75 / 0.27→0.3, combatRun 8→6.5, combatSprint 13→9.5, combatStrafe 1.22→1.0, combatBack 0.95→0.85; уворот 18/0.38 (Ск. 9/0.4)→8.6/0.45 (~3.0 м вместо 5.3), cd 0.6→0.7, invuln 0.1→0.15; перекат 15/0.6→7.5/0.7 (5.25 м вместо 9), cd 1→1.2. Дефолты HumanoidLocomotion.cs не менял.
- Копии: artifacts/буфер/ (+ skamius/, skamius-halberd/ обновлены до живых версий); бэкап: artifacts/backup-2026-12-12-skamius-spawn-speeds/; комментарий: artifacts/comments/2026-12-12/skamius_уворот_спавн_скорости.md
- Статус: csc 0 ошибок, 0 предупреждений в изменённых файлах (163 скрипта, с UNITY_EDITOR и без), в Play не проверялось. Коммита нет.

### 2026-12-12 / Skamius I (алебарда Скамиуса + гравилуч)
- Алебарда: НОВЫЙ Player/Skamius/HalberdData.asset (+.meta), повешена на Skamius.prefab (rightHandWeapon), щит снят (leftHandWeapon пусто, durability 0), линия клинка 1.15→2.2 / 0.45→0.9. Зона удара 9 м против 6 у меча (attackRange 6 vs 4), Reach 6.0 против 4.6. Урон 18, пробитие 1.3, windup 0.8. Блок древком: 50% пула обороны, проходит 70% → держит ~36 урона против ~100 у щита.
- Блок без щита (общий код, по умолчанию выкл.): WeaponData.cs (+9/−1: тип Halberd, canBlockWithoutShield, weaponBlockGuardMult, weaponBlockDamageMult), PlayerLoadout.cs (+11: CanWeaponBlock/HasAnyBlock), HumanoidCombat.cs (+14/−1: SetBlocking с блоком оружием, IsWeaponBlocking), PlayerResources.cs (+15/−4: TakeBlockedDamage для блока оружием). Акер, его меч и щит не менялись.
- НОВЫЙ Player/Skamius/HalberdVisual.cs (+201, .meta): процедурная алебарда, прячет модель меча и щита.
- SkamiusBrain.cs (+69/−3): блок древком, щит не зеркалит, автодобавление HalberdVisual и GravityBeam, OnBeamSlot (SkamiusBeamLink), стоит и смотрит по лучу, пока луч в работе.
- Гравилуч: НОВЫЙ Player/Magic/GravityBeam.cs (+695, .meta; внутри GravityShove). 5 зарядов (+1 за 3.5 с), клик — 1 заряд, держать — копить до 5, ПКМ — отмена. Урон дробящий 12+3·(N−1), пробитие 0.5+1·(N−1), отброс 1.4+0.9·(N−1) м (~90 кг), захват 0.12 с + пульсы 2+N за 0.3+0.06·N с.
- SpellBook.cs (+6/−1): SpellId.GravityBeam = ← ↑ ←. SpellController.cs (+116/−2, поверх CastQuick Borislav'а): ЛКМ копить/выстрел для формулы в руке; при SkamiusBeamLink.Active (Q1) ЛКМ управляет лучом Скамиуса (иначе свой); BlocksMelee учитывает луч. SpellHud.cs (+15/−1): строка формулы и зарядов.
- QuickSlotBar.cs, CombatController3D.cs, SpellComposer.cs, WeaponHitbox.cs, Player.prefab, сцены НЕ трогал.
- Бэкап: artifacts/backup-skamius-halberd/; копии: artifacts/буфер/skamius-halberd/; комментарий: artifacts/comments/2026-12-12/skamius_алебарда_гравилуч.md.
- Статус: csc 0 ошибок (163 рантайм-скрипта, с UNITY_EDITOR и без), GUID'ы проверены, в Play не проверялось. Коммита нет.

### 2026-12-12 / Borislav (быстрые слоты: две строки внизу, Q переключает; Q1 → луч Скамиуса)
- Новый Player/QuickSlotBar.cs (+ .meta): нижняя строка — пояс 4 слота (Z X V B, предметы из Inventory), верхняя — заклинания Q1–Q4 (Лечение/Луч, Щит, Столб света, Вспышка) с тусклой «Q» каллиграфическим шрифтом. Q переключает строки; в режиме заклинаний цифры 1–4 = слоты.
- Хук для Скамиуса I: SkamiusBeamLink.Active / Set(bool) / событие OnBeamToggled(bool) + SendMessage("OnBeamSlot", bool) на SkamiusBrain (без обязательного получателя) + QuickSlotBar.OnSpellSlotActivated(slot, kind). SkamiusBrain.cs и Skamius.prefab НЕ трогал.
- SpellController.cs: + CastQuick(SpellId, mana); SpellComposer.cs: гейт цифры 4 + AddComponent<QuickSlotBar> страховка; CombatController3D.cs: thrustKey Q→G (в Player.prefab 113→103), гейты цифр/Q; Player.prefab: компонент QuickSlotBar.
- Бэкап artifacts/backup-t87-quickslots/, копии artifacts/буфер/, комментарий artifacts/comments/2026-12-12/quickslots.md. csc 0 ошибок (160 скриптов, с UNITY_EDITOR и без), в Play не проверялось. Коммита нет.

### 2026-12-12 / LocalPC (линия удара — силуэт меча, тоньше, видна всегда с мечом)
- WeaponHitbox.cs (+81/−51): существующий меш удара (HitStrike) теперь силуэт меча (рукоять, гарда, клинок с сужением, острие) — новый BuildSwordMesh для прохода (BuildStrikeSector), укола (BuildStrikeCapsule) и позы вне удара (BuildReadyBlade). Ширина: поза вне удара полуширина 0.055 → 0.04 (у острия 0.024); проход был клин ±8° (≈0.28·range м на конце) → меч шириной 0.08 м; укол был полуширина радиуса зоны → тот же меч. Новые поля swordBladeHalfWidth 0.04, swordTipHalfWidth 0.024, swordTipLength 0.14, swordGuardHalfWidth 0.085, swordGuardThickness 0.03, swordGripLength 0.12, swordGripHalfWidth 0.014.
- sweepBladePad (8°) не менял — он участвует в попаданиях (AngleInSweep); попадания/зоны/тайминги не тронуты.
- «Всегда видна» уже обеспечивает Borislav: HumanoidCombat.TickBladeLine показывает линию у игрока при showBladeLine && !ForcePeace && IsArmed (вне удара — ShowReady в позе стойки, в ударе едет с проходом). HumanoidCombat.cs, SwordAttackVisual.cs, префабы, сцены не менял. Замечание: showZoneMesh = 1 в Player/Skamius.prefab рисует отдельную толстую зону — не трогал.
- Копия: artifacts/буфер/WeaponHitbox.cs; бэкап: artifacts/backup-t81-swordline/WeaponHitbox.cs.orig; комментарий: artifacts/comments/2026-12-12/линия_меча.md.
- Статус: dotnet build по DLL Unity — 0 новых ошибок (только известная ProPixelizer cameraDepthTarget), в Unity/Play не проверялось. Коммита нет.

### 2026-12-12 / WerewolfFix (стая: две цели, 60 с кружения, по 3 атакующих, не бить в спину)
- WerewolfPackManager.cs (+285/−31):
  - цели Акер и Скамиус, волки делятся между ними (`_targetOf`; сначала видимость, потом меньше назначенных, потом ближе);
  - слоты 2×`maxAttackersPerTarget` = 3 (FormerlySerializedAs maxAttackers), Orbit-слот выкл. (`useOrbitSlot`);
  - кольцо секторов вокруг каждой цели;
  - кружение `circleBeforeAttack` = 60 с от сбора кольца (`ringFormedMinWolves` = 3), до этого слоты пустые и все в Surround;
  - `ProvokedByPrey` — атака сразу, через `ReportProvoked(pos, by)`, работает и вне территории;
  - после кружения Drive → Fight; сброс по 5 с без контакта / LetGo / None.
- NpcPerception.cs (+38/−1): `SetForcedTarget` / `ClearForcedTarget` / `ForcedTarget`. Нет перебинда на ближайшего, сенсоры — только по цели; мёртвая или выключенная цель — откат. Утечки «видеть спиной» нет (у волков omni 0, конус 70).
- WerewolfAttackBrain.cs (+34/−8):
  - `FrontGateOpen` в MayAttackNow: близко + волк во фронтальном конусе цели ≤ 80° + цель в поле зрения волка ≤ 70°;
  - бонусы «сзади» выключены (`BehindTarget`): укус за ногу, внеочередной удар, сектор Skittish/Tense;
  - LooseFlank тянет к фронту.
- WerewolfBrain.cs (+4/−2): Provoke → `ReportProvoked(pos, target)` каждый раз; WantsCombatOnLock: ProvokedByPrey и (внутри или охотник) → бой.
- SurroundBrain, SkamiusBrain, WolfDuty, Tracks/Fauna не менял.
- Копии: artifacts/буфер/ (NpcPerception.cs, WerewolfBrain.cs, WerewolfAttackBrain.cs, WerewolfPackManager.cs, SHA256 совпадают). Комментарий: artifacts/comments/2026-12-12/wolf-pack-surround-attack.md.
- Статус: Roslyn 0 новых ошибок (только известная ProPixelizer cameraDepthTarget), в Play не проверялось. Коммита нет.

### 2026-12-12 / Skamius I (автобой Скамиуса)
- SkamiusBrain.cs (+600/−27): Скамиус сам вступает в бой — цель выбирает сам (_combatTarget, не из PlayerTargeting Акера): враги в радиусе 14 м, в конусе 140° или вплотную 4 м / насторожённые 8 м, с прямой видимостью (луч, Default/Terrain/Trees); оценка по дистанции + бонусы (вплотную, замахивается, рядом с Акером) + гистерезис. Бьёт через HumanoidCombat (TryHoldAttack/ReleaseAttack, серия 2 удара, strafe между ударами), двигается SetMove/SetFace (+Pathfinder). Поводок от Акера 22 м (+4). Учитывает CommandWheel: Free/Follow/Behind дерутся (в строю радиус 9), Wait — у своей точки, Retreat — не дерётся (у точки самозащита 3 м), Scout — самозащита. Не бьёт, пока Акер крадётся, а враг не насторожён. Не замахивается, если Акер/напарник в конусе удара (WeaponHitbox бьёт любого IDamageable, в т.ч. Акера). Призраки и манекены выкл. по умолчанию.
- Файлы: Assets/Alan_Fury/Player/Skamius/SkamiusBrain.cs. CommandWheel.cs, AllyBlockCoordinator.cs, Skamius.prefab, Акера, сцены, WeaponHitbox не менял (Skamius.prefab проверен: EnemyLayers=Fury, loadout/hitbox/оружие на месте).
- Копии: artifacts/буфер/skamius/SkamiusBrain.cs; бэкап: artifacts/backup-skamius-combat/SkamiusBrain.cs.orig; комментарий: artifacts/comments/2026-12-12/skamius_автобой.md; скрипт проверки: artifacts/skamius-combat/compile.ps1.
- Статус: csc 0 ошибок (159 рантайм-скриптов, с UNITY_EDITOR и без), в Play не проверялось. Коммита нет.

### 2026-12-12 / Borislav (линия клинка видна всегда, когда оружие в руке)
- HumanoidCombat.TickBladeLine: условие показа было `showBladeLine && BladeLineVisualAllowed && hitbox != null && !ForcePeace && IsInCombat` → стало `... && IsArmed`. У игрока линия видна, пока меч достанут, и вне боя (Neutral, вперёд). NPC по-прежнему не рисуют; скрытие при убирании, ForcePeace и смерти без изменений.
- Файлы: Humanoid/HumanoidCombat.cs (1 строка). Копия: artifacts/буфер/HumanoidCombat.cs; комментарий: artifacts/comments/2026-12-12/линия_клинка.md (дополнение).
- Статус: csc 0 ошибок (164 рантайм-скрипта), в Play не проверялось. Коммита нет.

### 2026-12-12 / Borislav (команды Скамиусу, колесо O)
- НОВЫЕ: Assets/Alan_Fury/Player/CommandWheel.cs (+181, колесо O + enum CompanionCommand), Assets/Alan_Fury/Combat/AllyBlockCoordinator.cs (+291, раздача блоков по секторам; папка Combat новая). .meta с GUID созданы.
- SkamiusBrain.cs (+524/−11): команды Follow/Wait/Behind/Retreat/HowAreYou/Scout, строй со стороной, зеркало оружия 0.25–0.55 с, крадётся за Акером, блок через координатор, IssueCommand/IssueToAll. По умолчанию Free (старое поведение).
- Player.prefab (+20): на корень Player добавлен CommandWheel (правки уворота/шага от соседней задачи сохранены). Skamius.prefab и сцены не трогал — координатор создаётся сам.
- Наброски CommandWheel/AllyBlockCoordinator в artifacts не нашлись — написаны заново.
- Копии: artifacts/буфер/skamius/; бэкап: artifacts/backup-t86-skamius-commands/; комментарий: artifacts/comments/2026-12-12/skamius_команды.md
- Статус: csc 0 ошибок (159 рантайм-скриптов, с UNITY_EDITOR и без), в Play не проверялось. Коммита нет.

### 2026-12-12 / Borislav (уворот, боевой шаг, перекат)
- Player.prefab (+5/−5): dodgeSpeed 9 → 18, dodgeDuration 0.4 → 0.38; combatWalk.speed 7 → 5.6, stepDistance 1 → 0.8, stepDuration 0.23 → 0.27. Дефолты в HumanoidLocomotion.cs не менял — скрипт общий с NPC (скелеты, dummy, Skamius), у них свои значения в префабах.
- HumanoidLocomotion.cs (+19/−5): в TryRoll убран мгновенный разворот LookRotation(_maneuverDir); запоминается поворот на старте переката, новый HoldRollRotation() в LateUpdate держит его, пока _isRolling; SnapRotationToTarget во время переката ничего не делает. Новые поля _rollLockRotation, _rollRotationLocked. HandleRotation при перекате по-прежнему не вызывается.
- Skamius.prefab (копия значений игрока) не трогал. Сцены переопределений не содержат.
- Копии: artifacts/буфер/HumanoidLocomotion.cs, artifacts/буфер/Player.prefab; бэкап: artifacts/backup-t85-locomotion/; комментарий: artifacts/comments/2026-12-12/уворот_и_перекат.md
- Статус: csc 0 ошибок (162 рантайм-скрипта), в Play не проверялось. Коммита нет.

### 2026-12-12 / Borislav (LocalPC)
- Линия клинка живёт всегда: HumanoidCombat.TickBladeLine — в проходе = BladeTipDir, в замахе доходит до начала дуги, вне удара остаётся в конце и тянется к позе стойки (Mid 0°, High +110°, Low −120°). PlaceSectorYaw стартует дугу от живой линии (цель на 0.15–0.85 прохода, дальше — прижатие; иначе старый старт по sweepHitAt). Игрок видит линию вне удара (ShowReady snap), NPC — нет. Попадания, замах, выбор формы не трогал.
- Файлы: Humanoid/HumanoidCombat.cs (+140/−3), Player/Combat/Weapon/WeaponHitbox.cs (+16/−5), Player/Combat/CombatController3D.cs (+3). Новые поля: trackBladeLine, showBladeLine, bladeLineMidYaw/HighYaw/LowYaw, bladeLineFollowSpeed, bladeLineWindupSpeed, bladeLineMinHitAt, bladeLineMaxHitAt.
- Копии: artifacts/буфер/, бэкап: artifacts/backup-t84-bladeline/, комментарий: artifacts/comments/2026-12-12/линия_клинка.md
- Статус: csc 0 ошибок (рантайм-скрипты), в Unity не проверялось. Коммита нет.

### 2026-12-10 / Skamius I (MissingReferenceException skamiusPrefab)
- Play: спавнер нашёл Акера (Player(Clone)), но упал MissingReferenceException в FootOffset (GetComponent на skamiusPrefab). GUID поля в SampleScene.unity на диске совпадает с Skamius.prefab.meta — ссылка правильная; битой она была, видимо, в памяти открытого Unity. Код не был защищён от обращения к Missing-объекту.
- Исправлено в Assets/Alan_Fury/Player/Skamius/SkamiusSpawner.cs: IsValidPrefab (try/catch + !go), ResolvePrefab с кэшем и автозагрузкой (AssetDatabase по пути → поиск Skamius t:Prefab → Resources), перепроверка перед землёй и Instantiate, защита FootOffset и Instantiate. Сцену, префаб, Акера не трогал. Коммита нет.
- Копии: artifacts/буфер/skamius/, дополнение в artifacts/comments/2026-12-10/skamius_мозг.md.
- Статус: csc 0 ошибок (с UNITY_EDITOR и без); в Play не проверялось. SkamiusBrain на Skamius.prefab есть.

### 2026-12-10 / Lesovik (3)
- MissingReferenceException skamiusPrefab: префаб и ссылка в SampleScene верны; спавнер держал устаревшую ссылку после долгого ожидания Акера. В SkamiusSpawner.cs (+9 строк) добавлен повторный ResolvePrefab() после «Акер найден». Бэкап: artifacts/backup-skamius-spawner/SkamiusSpawner.cs.orig, копия: artifacts/буфер/skamius/. Коммита нет, в Unity не проверялось.

### 2026-12-10 / Skamius I (исправление спавна)
- Skamius не появлялся: в SampleScene Акер создаётся только после Host (H / кнопка), а спавнер ждал его 10 с и сдавался; плюс спавнера не было в открытой сцене. SkamiusSpawner переписан: автосоздаётся при Play и при каждой загрузке сцены (RuntimeInitializeOnLoadMethod + sceneLoaded), если на сцене нет ни спавнера, ни Skamius; префаб — из поля / AssetDatabase / Resources; Акера ждёт без таймаута; ждёт землю до 5 с; высота с учётом подошвы капсулы; не спавнит на чистом клиенте и если Skamius уже есть; добавляет SkamiusBrain, если его нет на префабе. Подробные логи [SkamiusSpawner].
- Файлы: Assets/Alan_Fury/Player/Skamius/SkamiusSpawner.cs (переписан). SkamiusBrain.cs, Skamius.prefab (SkamiusBrain на нём уже повесил другой бот в 23:11), SampleScene.unity (спавнер добавлен туда кем-то в 23:11, сцена открыта в Unity — не трогал) НЕ менял. Акера не трогал. Коммита нет.
- Копии: artifacts/буфер/skamius/, дополнение в artifacts/comments/2026-12-10/skamius_мозг.md, бэкап старого спавнера: artifacts/backup-skamius-spawn/.
- Статус: csc 0 ошибок с UNITY_EDITOR и без; в Unity не проверялось. Внимание: SampleScene.unity изменён на диске, пока открыт в Unity — при запросе «Reload» согласиться (или не сохранять сцену поверх), иначе спавнер из файла пропадёт (автосоздание всё равно сработает).

### 2026-12-10 / Lesovik (2)
- Skamius не появлялся: на префабе не было SkamiusBrain, а SkamiusSpawner не стоял ни в одной сцене. Добавил SkamiusBrain на Skamius.prefab и объект SkamiusSpawner (с назначенным префабом) в SampleScene.unity. Бэкапы: artifacts/backup-skamius-spawner/. Скрипты не менял, коммита нет. В Unity не проверялось; сцена открыта в редакторе — нужен Reload.

### 2026-12-10 / Lesovik
- Префаб напарника Skamius (только визуал + тело): копия Player.prefab → Assets/Alan_Fury/Player/Skamius/Skamius.prefab; 10 материалов персонажа скопированы в Skamius/Materials/ (новые GUID) и перекрашены в серо-чёрную гамму; оружие, щит, рюкзак и меши удара NEANA — на оригинальных материалах. PlayerMovement3D→HumanoidLocomotion, CombatController3D→HumanoidCombat (настройки сохранены), удалены 14 игроковых скриптов (ввод, HUD, сеть, магия, Investiture, Inventory, PlayerVision, LocalLightNature). Корень Skamius, тег Untagged, слой Player.
- Файлы: новые — Player/Skamius/Skamius.prefab, Player/Skamius/Materials/*.mat (10). Player.prefab, Materials/AKER/* и скрипты не менялись. SkamiusBrain/SkamiusSpawner (Skamius I) не трогал; SkamiusBrain на префаб не добавлен.
- Комментарий: artifacts/comments/2026-12-10/skamius_prefab.md. Коммита нет.
- Статус: YAML проверен (нет висячих fileID); в Unity не проверялось.

### 2026-12-10 / Skamius I
- Мозг ИИ-напарника Skamius и спавнер. SkamiusBrain: регистрируется в PlayerRegistry (после Акера, без смены ResolvePrimary), следует за Акером на 5–10 м (дальше — подходит шагом/бегом/спринтом, ближе — ходит по кругу, между — стоит/переступает), осматривается; при опасности (NpcPerception ≤15 м или насторожённые ≤30 м) или оружии в руках сканирует по сторонам и достаёт оружие (DrawSword), не атакует. Pathfinder — если сетка готова, иначе напрямую. Ввод не читает. SkamiusSpawner: через 1 с после Start создаёт префаб в 4 м от Акера (угол 135°, высота по лучу, проверка проходимости).
- Файлы (новые): Assets/Alan_Fury/Player/Skamius/SkamiusBrain.cs, SkamiusSpawner.cs. Акера, префабы и сцены не менял. Коммита нет.
- Копии: artifacts/буфер/skamius/, комментарий: artifacts/comments/2026-12-10/skamius_мозг.md
- Статус: компиляция csc из Unity 2022.3.47f1 против Assembly-CSharp.dll — 0 ошибок; в Unity не проверялось. Префаб Skamius.prefab должен быть без PlayerMovement3D/CombatController3D и прочих скриптов ввода.

### 2026-12-06 / Rocky I
- Охотничьи тропы и выход охотников. Тропа не фиксированная: на каждый выход строится новая. Старт — ключевая точка: стык троп у границы пущи (узел WolfTrailNetwork, где Border встречается с OuterRing, 6 штук; без сети — те же точки формулой). Из неё тропа заходит в гекс снаружи пущи (кольцо 2), касающийся точки, и идёт через соседние гексы насквозь: центр гекса → середина общего ребра → центр следующего, 2–4 гекса, шаг наружу (70%) или вбок (не у границы пущи и не два раза подряд), извив ±10 м, точки через 25 м, гексы за краем карты пропускаются. Сид = RegionLayout.Seed + номер выхода (+ seedSalt).
- Охотники (WerewolfPackManager.Occupation.Hunter, назначение ~20% не менялось): идут к ближайшей ключевой точке (30% — ко второй) → по тропе наружу → 6 с на дальнем конце → той же тропой обратно → 12 с отдых в ключевой точке → новый выход. Охотник перестал быть охотником — выход снимается. Сеть выключена (useForHunters) — по-старому, HunterPoint.
- Гизмо (всегда, без выделения): красные шары с кольцом — ключевые точки; оранжевая двойная линия — тропа наружу, красная — обратный путь; шары — центры гексов, кубики — пересечение рёбер, бледный контур гексов тропы, кольцо — дальний конец, линия и куб от охотника к его точке; бледные — 6 последних завершённых. Вне Play и пока нет выходов — бледно-оранжевые примеры из каждой ключевой точки. Подписи — при выделении объекта HunterTrailNetwork. Меню: Alan Fury → Охотничьи тропы → Показывать гизмо / Добавить в сцену / Другие примеры троп.
- Файлы: новые — Assets/Alan_Fury/Tracks/WolfTrails/HunterTrailNetwork.cs, Tracks/WolfTrails/Editor/HunterTrailsMenu.cs; изменён — VRAGI/Fury/WolfDuty.cs (+7/−1: у охотника цель берётся из HunterTrailNetwork.TryGetGoal в PickGoal и каждый кадр в Update). WolfTrailNetwork.cs, WerewolfPackManager.cs, патрульные тропы (PatrolPoint: граница + возврат) НЕ менялись — сеть Skamius только читается. Сцены и префабы не трогал (Unity был открыт).
- Копии: artifacts/буфер/hunter-trails/ (новые файлы, WolfDuty.cs и WolfDuty.cs.orig), бэкап: artifacts/backup-hunter-trails/WolfDuty.cs.orig, комментарий: artifacts/comments/2026-12-06/охотничьи_тропы.md. Коммита нет.
- Статус: компиляция проверена csc из Unity 2022.3.47f1 против Library/ScriptAssemblies/Assembly-CSharp.dll (0 ошибок, с UNITY_EDITOR и без), в Unity не проверялось. Создаётся сам при загрузке сцены с LocationStream.
- Открытые вопросы: виртуальные охотники (далеко от игрока, режим Virtual) стоят на месте — AdvanceVirtual двигает только патруль; выход продолжится, когда волк снова материализуется. Во время боя/слежки за игроком тропа на паузе, потом волк возвращается к своей точке. Следы охотников для WolfTrailReader не пишутся.

### 2026-12-06 / Skamius I
- Звериные тропы волков в Воющей пуще (семёрка малых гексов: центр RegionLayout.CenterSmall(Howling) + 6 соседей). Сеть детерминирована от RegionLayout.Seed и координат пущи, строится сама после генерации территории (LocationStream.Begin → RegionLayout.Build), от игрока не зависит. 48 участков: из центра в центры соседей (12, через середины рёбер), контур центрального гекса (12), границы между внешними гексами от углов центра наружу (6), внешний край семёрки (18). Ломаные с извивом, шаг точек 10 м, ширина ~2 клетки (tileSize) ±30%. В MapGrid / IsRoad НИЧЕГО не пишется — растительность не вырубается, тропа идёт через корни/деревья.
- Гизмо: линии по типам (оранжевый — из центра, жёлтый — контур центра, фиолетовый — границы, голубой — внешний край), точки, ширина, узлы; в Play — зелёные точки, где волк прошёл. Вкл/выкл: Alan Fury → Звериные тропы → Показывать гизмо (или drawGizmos в инспекторе).
- Игрок (WolfTrailReader, стиль TrackMark/TrackChainVisual, TrackSoft): «[E] Читать след» → «Звериная тропа / Следы когтей / Чёрная жёсткая шерсть» (+ «Следу больше дня», если волки за сессию не проходили участок ±30 м), раскрытие ±30 м в обе стороны, проверка (заглушка навыка 0.35 + бонус свежести) → до ±90 м. След потерян (на тропе, видимой точки рядом нет) → «[E] Искать след»: на месте 3 с полоска (OnGUI), сдвиг >0.6 м прерывает, затем проверка.
- Проход волков: опрос раз в 0.5 с (WerewolfPackManager.Wolves, виртуальные волки через reflection _virtualWolves, все WerewolfLocomotion) — только чтение, поведение волков не менялось.
- Файлы (новые): Assets/Alan_Fury/Tracks/WolfTrails/WolfTrailNetwork.cs, WolfTrailReader.cs, Editor/WolfTrailsMenu.cs. Существующие файлы НЕ менялись; сцены и префабы не трогал (Unity был открыт).
- Копии: artifacts/буфер/wolf-trails/. Коммита нет.
- Статус: компиляция проверена dotnet build против Library/ScriptAssemblies/Assembly-CSharp.dll и DLL Unity 2022.3.47f1 (0 ошибок, с UNITY_EDITOR и без), в Unity не проверялось. Создаётся сам при загрузке сцены с LocationStream; для гизмо в режиме редактирования — Alan Fury → Звериные тропы → Добавить в сцену.

### 2026-12-06 / Lesovik
- Регион: кусты/камни/бурелом (и камни на болоте без записи в HexTypes) теперь добавляются кодом при построении карты (RegionHexMap.autoExtras, шаблоны-примитивы, 3 общих материала с GPU Instancing, без дублей, если слоты уже в префабах) — меню Create Hex Types больше не обязательно. Ёлки, дома, поверхность не менялись.
- Файлы: Map/RegionMap/RegionHexMap.cs (+190/−11 к версии до этого шага).
- Копии: artifacts/буфер/RegionHexMap.cs, бэкап: artifacts/backup-t83-autoprops/, комментарий: artifacts/comments/2026-12-06/регион_наполнение_поверхность.md (раздел «Дополнение t83»).
- Статус: компиляция проверена отдельным csc (0 ошибок), в Unity не проверялось.

### 2026-12-06 / Lesovik
- Региональная карта: кусты (6–10 чаща/темный лес/пуща, 2–4 лес, 0–1 роща), камни (чаща/пуща 1–3, болото 2–4, лес/темный лес 0–1), бурелом 1–2 (чаща/темный лес); новая запись «болото» (только камни); новые материалы с GPU Instancing, общие примитивы. Поверхность: шум цвета гекса, тон по типу, бленд края к соседям, вариация призм (3 общих материала на гекс); Воющая пуща без изменений. Ёлки, дома, высоты, PaintZones не тронуты.
- Файлы: Map/RegionMap/Editor/HexTypesSetup.cs (+66/−9), Map/RegionMap/RegionHexMap.cs (+154/−1).
- Копии: artifacts/буфер/, бэкап: artifacts/backup-t82-regionfill/, комментарий: artifacts/comments/2026-12-06/регион_наполнение_поверхность.md
- Статус: компиляция проверена отдельным csc (0 ошибок), в Unity не проверялось. Нужно: Alan Fury → Create Hex Types, затем пересобрать карту.

### 2026-12-06 / Lesovik
- Кусты (bush, berry_bush): ×1.45, ярче; колыхание шейдером Nature/BushBillboard (ветер + прогиб от игрока ближе 1.8 м, GPU Instancing, глобальный _BushPlayerPos); растут пятнами 3–7 (хеш ячеек + Perlin), только свободная трава, отступ от деревьев 1 клетка. Только streaming-режим плейсера.
- Файлы: Assets/Alan_Fury/Map/SpriteVegetationPlacer.cs (+196/−6), Map/Forest/Resources/ForestSprites/BushBillboard.shader (новый).
- Копии: artifacts/буфер/, бэкап: artifacts/backup-t81-bushes/, комментарий: artifacts/comments/2026-12-06/кусты.md
- Статус: скрипты скомпилировались в открытом Unity без ошибок, шейдер и вид в игре не проверялись.

### 2026-12-06 / LocalPC
- Тестовые лесные спрайты (6 типов: bush, berry_bush, grass_tuft, fern_herbs, mushroom_brown, mushroom_flyagaric): новый режим streaming в SpriteVegetationPlacer — секторы вокруг игрока в мире LocationStream, бюджет на кадр (1 сектор / 2 мс), только свободные клетки травы и не ближе 1 клетки от дерева (флаги MapGrid в координатах окна), плотность 0.2, до 2 на клетку, поворот по камере (45,45,0), инстансинг URP Lit cutout. Создаётся сам при старте (без правки сцены), выключатель — меню Alan Fury → Forest Sprites. GrassField, NaturePlacement, LocationStream не трогал.
- Файлы: Assets/Alan_Fury/Map/SpriteVegetationPlacer.cs (+697/−0), Map/Forest/Editor/ForestSpriteImport.cs (новый, 117 строк), Map/Forest/Resources/ForestSprites/*.png (6 новых).
- Копии: artifacts/буфер/ (и ForestSprites/), бэкап: artifacts/backup-t80-forestsprites/, комментарий: artifacts/comments/2026-12-06/лесные_спрайты.md
- Статус: готово, в Unity не проверялось. Подбор (collectible) без ItemData не создаётся.

### 2026-12-06 / WerewolfFix
- Четыре субтитра: «Вы ранены», «Вы устали» / «Стамина на исходе» / «Второе дыхание», «Свет наполняет вас», «Начало сессии» + «Вы в Воющей пуще» (название места из RegionLayout / HexSpawnRequest).
- Файлы: GameMessages.cs (+29), PlayerResources.cs (+12/−1), InvestitureLight.cs (+3), LocationStream.cs (+4). WoundTracker, HexRegionEntry, PlayerSpawnPoint не трогал.
- Копии: artifacts/буфер/, комментарий: artifacts/comments/2026-12-06/game-messages-ui.md (дописан раздел).
- Статус: готово, в Unity не проверялось.

### 2026-12-06 / LocalPC
- Бег игрока: run.speed 9→7.8, stepPlantFloor 0.85→0.62 (stepHop 0.12 без изменений). В HumanoidLocomotion при резком развороте на обычном беге скорость больше не телепортируется: старый импульс затухает экспоненциально (runTurnInertia=0.35 с), разгон в новое направление за runTurnAccelTime=0.3 с, порог угла runTurnMinAngle=40°. Только PlayerMovement3D, gait 2, не бой, не спринт, не скрытность. SampleScene и DEMKA эти поля не переопределяют.
- Файлы: Assets/Alan_Fury/Player/Prefab/Player.prefab (2 числа), Assets/Alan_Fury/Humanoid/HumanoidLocomotion.cs (+68/−12).
- Копии: artifacts/буфер/, бэкап: artifacts/backup-t79-run/, комментарий: artifacts/comments/2026-12-06/бег_занос.md
- Статус: готово, в Unity не проверялось.

### 2026-12-06 / LocalPC
- Запекание травы: кэш AcceptCell/CellOpen по клеткам сектора (+бордюр 1), высота травы одним Raycast на клетку вместо Raycast на точку, бюджет на кадр (sectorsPerFrame=1, bakeBudgetMs=4; сектор печётся по колонкам между кадрами, приоритет: свой сектор → ближайшие), InverseTransformPoint → одна матрица. Цвета/плотность/шейдер не менялись.
- Файлы: Assets/Alan_Fury/Map/Forest/GrassField.cs (+322/−81 к HEAD). Новые поля: sectorsPerFrame, bakeBudgetMs, busyCheckEveryNFrames, useRaycastHeight.
- Копии: artifacts/буфер/GrassField.cs, бэкап: artifacts/backup-t78-grassbake/, комментарий: artifacts/comments/2026-12-06/трава_запекание.md
- Статус: готово, в Unity не проверялось.

### 2026-12-06 / WerewolfFix
- UI сообщений: субтитры по центру внизу и лог урона слева внизу (OnGUI, сам создаётся при старте, шрифт Press Start 2P, OFL).
- Файлы: UI/GameMessages.cs (новый, 362 строки), UI/Resources/GameMessages/PressStart2P-Regular.ttf + лицензия (новые); подключения: WerewolfStats.cs (+3), PlayerResources.cs (+3), WerewolfBrain.cs (+5), WerewolfPackManager.cs (+10).
- Копии: artifacts/буфер/ (GameMessages.cs и 4 изменённых), комментарий: artifacts/comments/2026-12-06/game-messages-ui.md
- Статус: готово, в Unity не проверялось. «Мастерский удар» и «Кровотечение» игрока не подключены (см. комментарий).

### 2026-12-04 / WerewolfFix
- Поведение территории: сталк снаружи, отгон/бой внутри, вой с решением альфы.
- Файлы: WerewolfPackManager.cs (+219), WerewolfBrain.cs (+105), WerewolfAttackBrain.cs (+41), WolfDuty.cs (+9), WerewolfAlphaStalker.cs (+4).
- Копии: artifacts/буфер/, комментарий: artifacts/comments/2026-12-04/wolf-territory-behavior.md
- Статус: готово, в Unity не проверялось.

### 2026-12-04 / LocalPC
- Спавн по семёрке (TerritorySpawnPoint), spawnCount=12, непрерывный шаг далеко, ~20% охотников.
- Файлы: WerewolfPackManager.cs, WolfDuty.cs.
- Копии: artifacts/буфер/Werewolf/, комментарий: artifacts/comments/2026-12-04/волки_стая.md
- Статус: готово.

### 2026-12-04 / (этот чат)
- Исходные правки спавна и абстрактного шага в artifacts/scripts/Werewolf/.

## Текущие задачи
- (пусто)

## Очередь / идеи
- Проверить в игре: сталк снаружи, вой и отгон на территории, только охотники за край.
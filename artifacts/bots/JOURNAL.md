# Журнал ботов — Alan Fury

Общий файл для координации. Перед любой правкой читай этот файл. После правки дописывай сюда.

## Правила
- Перед началом задачи — смотри раздел «Текущие задачи» и «Последние изменения».
- Если трогаешь файл, который недавно менял другой бот — сначала сверься или спроси.
- После правок: кратко что сделал, какие файлы, +/− строк, куда положил копии.
- Не дублируй уже сделанное.

## Последние изменения (новые сверху)

### 2026-12-25 / Henryn (починка системы оленей, фауны и звериных троп)
- Гекс-стрим и спавн: `FaunaHerdManager.cs` (+145/−44) стартует стадо по готовности `MapGrid` в `LocationStream.driveWorld` без 120-сек ожидания `Pathfinder`, добавлен `ClearHerd()` для `Spawn Herd Now` и runtime-проверка `IsPrefabInstanceHealthy` с автоматическим fallback на debug-капсулу.
- Тропы и цикл выпаса: `DeerTrailNetwork.cs` (+386/−54) передаёт абсолютные координаты в `LocationStream.ZoneAt`, равномерно сэмплирует всё окно (с fallback-кольцом), перештамповывает `OccupancyFlags.Road` по фактическим вейпоинтам при каждом сдвиге окна `MapGrid`, строит визуальную ленту тропы `DeerTrailMesh` по рельефу и корректно считает `EdgeExitPoint`. `DeerBrain.cs` (+113/−31) после выпаса идёт к `(_wpIndex + 1) % WaypointCount` без пропуска вейпоинтов, ослабляет сплочённость у точек выпаса и обходит стволы feeler'ами без `Pathfinder`. `DeerLocomotion.cs` (+51/−16) использует `trails.SampleY` (и `RaycastNonAlloc` без самопопадания), гравитацию в `Stop()` и проверку `_cc.enabled`.
- Префаб и охота волков: с `Assets/ithappy/Animals_FREE/Prefabs/Deer_001.prefab` (в `.gitignore`) сняты 2 missing scripts; добавлен `DeerWolfHuntStub.cs` (новый, +205) + `DeerPerception.NotifyExternalThreat` (+31/−1) для `Notice / ChaseStub` и `NotifyHuntNearby` без правок скриптов волков.
- Не трогались: волки, `Tracks/`, `Nature/`, анимации игрока. Комментарий: `artifacts/comments/2026-12-25/fauna-deer-fix.md`.
- Статус: csc (Runtime 178 скриптов) — 0 ошибок, 0 предупреждений в файлах фауны; в Play не проверялось. Коммита нет.

### 2026-12-25 / Lesovik (фиксы природы, стриминга и растительности)
- DEMKA: подключён `Nature/Forest.asset` к `NaturePlacement` (`Scenes/DEMKA.unity`), в `NaturePlacement.cs` добавлены поиск `Leshiy` по сцене, runtime-фоллбэк `Forest` и `EnsureGrassField()` (создаёт и привязывает `GrassField` с `Nature/GrassStrip`, если в сцене нет `Leshiy`).
- SampleScene: выключены (`enabled: 0`) пустые слои «Кусты» на `Leshiy` и `NaturePlacement` (визуальные кусты уже рисует `SpriteVegetationPlacer`).
- Утечка мешей: в `ChunkedTerrainBuilder.ReleaseStreamChunk` добавлен `DestroyRuntimeMeshes` (освобождает runtime-меши чанка и дочерней дороги `Road` без двойного Destroy и без удаления ассетов), в `LocationStream.OnDestroy` — очистка `_roadMat`.
- Высоты и гексы: единые `RegionLayout.HexSeed` и `RegionLayout.HexBaseHeight` для `RegionHexMap.CreateHex` и `LocationStream.HexHeight` (с документацией сглаживания); `LocationStream.DensityAt` переведён на центр клетки `(x + 0.5f)`.
- Дороги в hex-режиме: в `NaturePlacement` добавлен `FootprintHitsRoadStream` (для деревьев `fp + 2`), чтобы кроны не залезали на дорогу.
- Логи и fade: добавлен `verboseLogs = false` в `NaturePlacement`, `NatureRenderer`, `GrassField`, `LocationStream`, и `logBake = false` в `SpriteVegetationPlacer` + сценах; в `NatureRenderer.DrawFadingOne` реализована фаза затемнения `t < 1` через `_oneBlock` (без аллокаций). Instancing для ProPixelizer не трогался.
- Файлы: `NaturePlacement.cs` (+57/−10), `NatureRenderer.cs` (+40/−4), `GrassField.cs` (+5/−1), `ChunkedTerrainBuilder.cs` (+46/−0), `LocationStream.cs` (+27/−11), `RegionHexMap.cs` (+21/−2), `SpriteVegetationPlacer.cs` (+4/−3), `DEMKA.unity` (+2/−2), `SampleScene.unity` (+3/−3).
- Бэкап: `artifacts/backup-2026-12-25-nature-fixes/`; буфер: `artifacts/буфер/`; комментарий: `artifacts/comments/2026-12-25/природа_стриминг_фиксы.md`.
- Статус: csc Runtime и Editor — 0 ошибок, 0 предупреждений в изменённых файлах; в Play не проверялось. Коммита нет.

### 2026-12-25 / Borislav (пост-пулл фиксы: анимации Степана, мусор, спавн баньши/призрака, копейщики)
- Анимации: новый `Assets/Alan_Fury/Player/Controller/StepanAnimDriver.cs` сам вешается на персонажей с `AKER_A_K` и через `HasState` + `CrossFadeInFixedTime` запускает `Dodge` (уворот), `SNEAK IDLE`/`SNEAK_Walk` (`IsSneaking`), `AKER_LEVITATE` (ульта `IsUltActive`), `STAGGER` (лёгкий шок), `FALL`→`STAND_UP` (тяжёлый шок; при смерти — `FALL` и лежит), `BASH_1`→`BASH_2` (слой LeftArm, вместо старых `Boxing`/`Sword And Shield Block`). Контроллер не менялся, старые переходы и `BLOCKING` целы. `HumanoidCombat.cs` (+2/−0): свойство `ShockRemaining`.
- Мусор: `Assets/Alan_Fury.zip` + `.meta`, пустая `Assets/Alan_Fury/artifacts` + `artifacts.meta` перенесены в `artifacts/backup-postpull-fixes/`.
- Спавн: новый `Assets/Alan_Fury/Map/PostPullEnemyBootstrap.cs` в сцене с `LocationStream` создаёт `BansheeDenPoint (auto)` и ставит `ghost-set (1).prefab` рядом с игроком, если их нет. Сцены не правились (Unity был открыт).
- Копейщики: новый `VRAGI/Skeletons/SkeletonSpearman.prefab`, назначен в `spearmanPrefab` у `Mr Dudec.prefab` (+3). `Mr Dudec` в сценах не стоит.
- Проверка: csc 0 ошибок (runtime 177 с/без UNITY_EDITOR, Editor 5). В Play не проверялось. Коммита нет.
- Бэкап: `artifacts/backup-postpull-fixes/`; буфер: `artifacts/буфер/postpull-fixes/`; комментарий: `artifacts/comments/2026-12-25/пост_пулл_фиксы.md`.

### 2026-12-25 / Rocky I (починка звериных и охотничьих троп)

- 1. Патрульные волки ходят по сети звериных троп
- `Tracks/WolfTrails/WolfTrailNetwork.cs`: новые `TryGetPatrolPoint(hexIndex, pointIndex, out point, out count)` и `TryNextPatrolIndex(...)`. Для каждого внешнего гекса пущи собирается кольцо из контрольных точек сети вокруг него (контур центрального гекса + границы + внешний край, без спиц), точки упорядочены по углу. Кольцо пересобирается при перестройке сети.
- `VRAGI/Fury/WolfDuty.cs`: патруль (живой и далёкий/Abstract) берёт цели через `PatrolGoal` / `NextPatrolIndex` — из кольца сети, а если сети нет или кольцо не собралось — как раньше `WerewolfPackManager.PatrolPoint` / `NextPatrolPoint`. Живой патруль теперь ведёт `WolfDuty` и переключает точку при подходе ближе `patrolArriveDistance` (4 м).
- `WerewolfPackManager.AdvanceVirtual`: виртуальный патруль тоже переходит по точкам кольца сети (с тем же запасным вариантом).

- 2. Один источник MoveTo у живых охотников и патрульных
- `WolfDuty.DrivesMove(Component)`: true, если живой волк с `WolfDuty` сейчас ведётся им (патруль или охотник) и не занят боем/слежкой/охотой стаи.
- `WerewolfHuntPatrol.Update`: при `DrivesMove` не вызывает `Follow` (ни по маршруту, ни при разбросе); взгляд по сторонам, остановки, броски и передача сведений остаются. `WolfDuty.BlocksMove` не менялся.

- 3. Виртуальные охотники
- `HunterTrailNetwork.AdvanceVirtualHunter(id, body, ref virtualPosition, dt, speed)`: двигает выход от `virtualPosition` на speed·dt — к ключевой точке, наружу, 6 с на дальнем конце, обратно, 12 с отдыха, новый выход. Ключ выхода — Transform тела (сохраняется и у выключенного тела), поэтому после материализации волк продолжает тот же выход. Если тела нет — ключ по стабильному id записи.
- `WerewolfPackManager.AdvanceVirtual`: для записей в режиме Virtual с ролью Hunter вызывает этот метод (шаг 3,1 м/с × `virtualAdvanceInterval`). Фильтр `PresenceMode.Virtual` от WerewolfFix сохранён.

- 4. Осмотр охотничьих троп
- `HunterTrailNetwork.TryFindNearestTrail(world, maxDist, out HunterTrailSample)`: ближайшая точка линии активной или недавно завершённой (история) охотничьей тропы, направление вдоль тропы, активность, возврат, время завершения.
- `WolfTrailReader`: если звериная тропа не предлагает чтение/поиск, а рядом (6 м) есть охотничья тропа — `[E] Осмотреть охотничью тропу` → «Охотничья тропа / Следы волчьих лап уходят на … / Охотник прошёл недавно | Охотник уже возвращается | След свежий | След недавний | След оставлен раньше в этой сессии». Работает и когда сети звериных троп нет. Приоритет [E] у метки TrackMark (правка Ginger) сохранён.

- 5. Честная свежесть следа
- Вместо «Следу больше дня» при отсутствии проходов в этой сессии: если волк проходил участок — «Свежий след» (≤3 мин), «Недавний след» (≤15 мин) или «Волки проходили здесь в этой сессии, около N мин назад»; если проходов не было — «Свежих проходов волков за эту сессию нет», и только если сессия длится больше суток — «Следу больше дня».

- Оговорки
- Кольцо патруля строится по углу вокруг центра внешнего гекса; форма зависит от извива троп — проверить в Scene view.
- Компиляция: Roslyn Unity 2022.3.47f1 (Assembly-CSharp, с UNITY_EDITOR и без) — 0 ошибок. В Play не проверялось.
- Во время работы WerewolfFix перезаписал `WolfDuty.cs` и `WerewolfPackManager.cs`; правки наложены заново поверх его версии, его изменения сохранены.
- Копии: `artifacts/буфер/trails-fix-2026-12-25/`; исходники до правок: `artifacts/backup-trails-fix-2026-12-25/`. Коммита нет.

### 2026-12-25 / Ginger (правки следов / запаха)
- Система следов в `Assets/Alan_Fury/Tracks/`: следы живут до конца сессии, волки идут по цепочке, спавн реже и от окружения, приоритет [E] у ближайшей метки, подключены следы оленей. Локомоция/стая волков, `WerewolfInvestigate`, природа, олени и анимации не трогались.
- Файлы: `TrackRegistry.cs` (+2/−2), `TrackChain.cs` (+3/−3), `TrackPoint.cs` (+15/−4), `TrackFactory.cs` (+6/−0), `TrackBootstrap.cs` (+58/−4), `TrailSpawner.cs` (+24/−3), `WolfTrackSensor.cs` (+188/−6), `TrackMark.cs` (+72/−0), `WolfTrails/WolfTrailReader.cs` (+1/−7), `Map/WolfSummonPoint.cs` (+1/−0).
- Время жизни точек 110 → 0 = без истечения; `TrackBootstrap` переживает смену сцены и чистит реестр/корень фабрики при загрузке новой сцены. `WolfTrackSensor` сам переставляет cue на следующую метку цепочки, на голове — вперёд по `SuggestedDirection`, пройденные метки помнит 90 с. `sampleMeters` 4 → 8, полный шанс только на трудной клетке / у дерева / в укрытии, на открытой земле ×0,12. `TrackMark.HasPriorityInteract()` — одно нажатие E осматривает только ближайшую метку; `WolfSummonPoint` уступает следу. `TrackBootstrap` вешает `TrailSpawner` с `Source.Deer` на объекты с `DeerBrain`. `CollectablePlant` не трогала (создаётся природой).
- Бэкап: `artifacts/backup-2026-12-25-tracks/`; копии: `artifacts/буфер/tracks-scent/`; комментарий: `artifacts/comments/2026-12-25/tracks-fixes.md`.
- Статус: Roslyn 0 ошибок, 0 предупреждений (Runtime и UNITY_EDITOR), в Unity Play не проверялось. Коммита нет.

### 2026-12-25 / WerewolfFix (критические баги оборотней)
- Починены критические баги стаи, локомоции, боя и восприятия в `Assets/Alan_Fury/` (природа, следы, олени, скелеты и анимации игрока не трогались).
- Файлы (изменение к предыдущему состоянию): `VRAGI/Fury/WerewolfSurroundBrain.cs` (+12/−3), `VRAGI/Fury/WerewolfCombat.cs` (+46/−5), `VRAGI/Fury/Pack/WerewolfPackManager.cs` (+139/−58), `VRAGI/NpcPerception.cs` (+17/−5), `VRAGI/Fury/WerewolfLocomotion.cs` (+23/−4), `VRAGI/Fury/WolfDuty.cs` (+4/−0), `VRAGI/Fury/Pack/WerewolfHowl.cs` (+6/−4).
- Исправлено: гистерезис кольца окружения 20–32 м (`WerewolfSurroundBrain`); проверка дистанции/живости/одиночной хватки, урон прыжка и прерывание прыжка в воздухе (`WerewolfCombat`); назначение `Occupation.Patrol` в мире и охоте, сохранение `CharacterController` в `PlaceOnPatrol`, убран двойной `AdvanceAbstract`, фильтр `PresenceMode.Virtual` в `AdvanceVirtual`, фикс `CollapseIntoDen`/`MaterializeOneResting`, раздельный фронт-токен на Акера/Скамиуса и фронтальный `RequestJump` (`WerewolfPackManager`); `DrawSight`/`DrawFarCircle` в `#if UNITY_EDITOR` без тяжёлого обхода сетки в Play (`NpcPerception`, `WolfDuty`); полная остановка `_vaulting`/`IsClinging` при смерти и гравитация в `TickClingHold` (`WerewolfLocomotion`); убрано эхо `Rally` на `Rally` и GC в `EnsureCdArray` (`WerewolfHowl`).
- Копии: `artifacts/буфер/`; комментарий: `artifacts/comments/2026-12-25/werewolf-critical-fixes.md`.
- Статус: Roslyn Runtime + `UNITY_EDITOR` — 0 новых ошибок (осталась только старая `ProPixelizer` `cameraDepthTarget`), в Unity Play не проверялось. Коммита нет.

### 2026-12-25 / Lesovik (баньши и территория 1 гекс)
- Новые скрипты в `Assets/Alan_Fury/Banshee/`: `BansheeDenPoint.cs` (+237), `BansheeScream.cs` (+316), `BansheeBrain.cs` (+533). Готовых файлов в буфере/scripts не было — создано с нуля под живые API.
- `Assets/Alan_Fury/Map/RegionMap/RegionHexMap.cs` (+32/−0): в `RegionLayout` добавлены `BansheeHex` (1 маленький гекс рядом с Воющей пущей; `seed=42 shift=1 Howling=(-1,0) HowlingCenterSmall=(-2,-1) BansheeHex=(-4,-1) BansheeSuper=(-2,0)`), `BansheeSuper`, `IsBansheeHex` и `KindAtTerrain` → «территория баньши» без сдвига существующего RNG.
- `Assets/Alan_Fury/Map/LocationStream.cs` (+5/−0): в Gizmos добавлены подпись «баньши» и фиолетовая рамка её гекса.
- Логика: наземный патруль через `HumanoidLocomotion` + `Pathfinder` в пределах одного гекса + буфер 20 м; ближний бой через `HumanoidCombat` (`TryHoldAttack` / `TryLightForm`); круговой (спец) и конусный крики без `Update` (расчёт строго в момент каста, `MapGrid.SightCoverMode.Full` глушит, `MaxHeight` режет, направленный блок щитом/оружием снижает урон и отброс).
- Бэкап: `artifacts/backup-2026-12-25-banshee/`; буфер: `artifacts/буфер/` и `artifacts/буфер/banshee/`; комментарий: `artifacts/comments/2026-12-25/banshee.md`.
- Статус: csc 0 ошибок, 0 предупреждений в новых/изменённых файлах (Runtime 175 / Editor 180 скриптов), в Play не проверялось. Коммита нет.

### 2026-12-25 / WerewolfFix
- Интеграция системы отрядов скелетов (стратегия-стиль) и субтитров команд в `Assets/Alan_Fury/`; волки не трогались.
- Файлы: `VRAGI/Skeletons/SkeletonSpearmanBrain.cs` (новый, +257), `VRAGI/Skeletons/SkeletonSquad.cs` (+288/−43), `VRAGI/Skeletons/SkeletonArcherBrain.cs` (+2/−6), `VRAGI/Skeletons/SkeletonBrain.cs` (+12/−9), `UI/SubtitleSystem.cs` (новый, +103).
- Исправлены ошибки компиляции (`SetThreat` → `DesignateTarget`, `TryHoldAttack(false)` → `TryThrust()`), убран покадровый спам звука/субтитров в приказах, `IsCaptain` расширен на копейщиков, `AllInSlots` не блокирует залпы при атаке копейщиков, в `SubtitleSystem` шрифт переведён на `LegacyRuntime.ttf`.
- Копии: `artifacts/буфер/Skeleton/` и `artifacts/буфер/SubtitleSystem.cs`; комментарий: `artifacts/comments/2026-12-25/skeleton-squads-integration.md`.
- Статус: Roslyn 0 новых ошибок (осталась только старая `ProPixelizer` `cameraDepthTarget`), в Unity Play не проверялось. Коммита нет.

### 2026-12-25 / Borislav (возврат призрака с дронами и боем)
- `Assets/Alan_Fury/VRAGI/GHOST/`: `GhostHost.cs` (+255/−0, бой: плевок, кислота вблизи, атаки эскорта, взрыв дронов, бегство, фаза 2), `GhostFlyer.cs` (+95/−1, пролёт с уроном, залп фазы 2), `GhostStats.cs` (+2/−0, LastHitTime). Новые `GhostSpit.cs` (липкий плевок: урон + замедление + горение) и `GhostBurn.cs` (горение, тик раз в 0.5 с) + .meta (guid fb1ae7791f4140368d880a65c0d86390 / ee65525fbcb64533ac7a898509621d7f).
- `Assets/Alan_Fury/Humanoid/HumanoidLocomotion.cs` (+24/−1): НЕ заменён приложенным файлом (тот старее, без правок дриад/ульты/шага) — влит только `ApplySlow(mult, duration)` + `SlowMult()`, множитель применяется рядом с ExternalSlowMultiplier (замедление пней сохранено).
- Префабы уже были: хост `ghost-set (1).prefab` (GhostHost + GhostStats + NpcPerception), летун `ghost-set 1.prefab` (GhostFlyer + GhostStats + NpcPerception, модель ghost-set.fbx). В хосте `escortPrefab` был пуст — подключён `ghost-set 1.prefab`. В сценах призрака нет, в сцены не добавлял.
- Бэкап: artifacts/backup-ghost-restore/; копии: artifacts/буфер/ghost-restore/.
- Статус: csc Unity 2022.3.47f1 — 0 ошибок (175 runtime-скриптов, с UNITY_EDITOR и без; editor-сборка тоже 0 ошибок), в Play не проверялось. Коммита нет.

### 2026-12-20 / Lesovik (дриады и пни-миньоны)
- Новые скрипты в `Assets/Alan_Fury/VRAGI/Dryads/`: `DryadStats.cs` (+94), `DryadArrow.cs` (+248), `StumpMinion.cs` (+458), `DryadBrain.cs` (+449), `DryadTerritory.cs` (+463).
- `Assets/Alan_Fury/Humanoid/HumanoidLocomotion.cs` (+36/−0): добавлено складывающееся внешнее замедление (`SetExternalSlow`/`ClearExternalSlow`, пол 0.2) для пней без изменения базовых скоростей.
- Логика: лесной патруль через `Pathfinder` без воя; при входе — предупредительный выстрел у ног и субтитр «вам здесь не рады»; в бою — стрельба каждые 6 с (пробитие 28 урона или блочный тупой отброс); при сближении — постоянные пни вылезают из деревьев/кустов `NaturePlacement`, прилипают и складывают замедление; авто-бутстрап тестовой территории в ~48 м от старта.
- Бэкап: `artifacts/backup-2026-12-20-dryads/`; буфер: `artifacts/буфер/dryads/` (+ `HumanoidLocomotion.cs`); комментарий: `artifacts/comments/2026-12-20/dryads.md`.
- Статус: csc 0 ошибок, 0 предупреждений (168 скриптов, runtime + UNITY_EDITOR), в Play не проверялось. Коммита нет.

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
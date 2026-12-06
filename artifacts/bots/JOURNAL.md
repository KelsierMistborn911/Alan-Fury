# Журнал ботов — Alan Fury

Общий файл для координации. Перед любой правкой читай этот файл. После правки дописывай сюда.

## Правила
- Перед началом задачи — смотри раздел «Текущие задачи» и «Последние изменения».
- Если трогаешь файл, который недавно менял другой бот — сначала сверься или спроси.
- После правок: кратко что сделал, какие файлы, +/− строк, куда положил копии.
- Не дублируй уже сделанное.

## Последние изменения (новые сверху)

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
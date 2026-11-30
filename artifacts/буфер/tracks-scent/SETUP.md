# Tracks / Scent — цепочки следов (Alan Fury)

Только скрипты в `Assets/Alan_Fury/Tracks/`. Существующие `.cs` вне Tracks, `.prefab`, `.unity` не трогались
(`NpcPerception`, `WerewolfInvestigate`, `MapGrid`, `LocationStream`, Nature — без правок). Коммита нет.

## Файлы

| Файл | Назначение |
|------|------------|
| `TrackKind.cs` | Enum источника (Player/Wolf/Deer/Unknown) и взаимодействия (Flatten/Drop/Break) |
| `TrackPoint.cs` | Точка цепочки: `spawnedAt` (Time.time) + закодированный payload `code` + клетка/гекс; `Decode()` / `BuildInspectText(quality)` |
| `TrackChain.cs` | **Новый.** Цепочка (полилиния) точек одного существа: хвост = старые, голова = новые |
| `TrackHexCulling.cs` | **Новый.** Зона обработки: гекс игрока + соседние |
| `TrackMark.cs` | Видимая метка (диск + акцент + world-пин на `promptHeight = 3.6`), осмотр E; ссылка на свою цепочку |
| `TrackRegistry.cs` | Цепочки по ownerId + плоский список меток; `GetOrCreateChain` / `Append` / `TickCleanup`; радиус-запросы |
| `TrackFactory.cs` | Runtime-визуал `TrackMark_*` под `ScentTracks` (без изменений визуала) |
| `TrailSpawner.cs` | На мувере: каждые ~4 м бросок шанса; успех → точка в конец своей цепочки |
| `WolfTrackSensor.cs` | Запах **или** конус+`HasSightLos` → `NpcPerception.ReportCue`; следующая метка — по цепочке |
| `TrackBootstrap.cs` | Автоподключение + тик очистки хвостов |

## Визуал

Как раньше: **отдельные метки** на точках (диск на земле + акцент + всегда видимый пин/TextMesh на 3.6 м).
Никаких LineRenderer / сплошной линии — цепочка только в данных.

## Точка: время + закодированная инфа

`TrackPoint.code` (uint) — источник истины, строки не хранятся:

| биты | поле |
|------|------|
| 0..2 | source |
| 3..5 | interaction |
| 6..13 | strength (0..255) |
| 14..21 | facing (угол XZ, 0..255 → 0..360°) |
| 22 | hasCell |
| 23 | hasHex |
| 24 | breakBefore (разрыв цепочки перед точкой) |

Плюс поля: `spawnedAt`, `worldPos`, `cellX/cellZ` (MapGrid), `hexQ/hexR` (LocationStream), `ownerId`, `seq`.
Свойства `source / interaction / strength / facing` — только чтение, декодируются из `code`.

Расшифровка — в момент чтения:
- игрок: `TrackMark` по E → `point.BuildInspectText(strength × 0.65 + inspectSkillStub)`;
- волк: `WolfTrackSensor` при новой метке → `LastReading = point.Decode()`, `LastReadText = BuildInspectText(strength × 0.65 + readSkill)`.

Возраст в тексте — реальный (`Time.time - spawnedAt`), относительно lifetime:
«Совсем свежий» (<20%) / «Недавний» (<50%) / «Остывающий» (<80%) / «Почти выветрился»; при высоком качестве — «(~N с)».

## Цепочка

- Ключ: `ownerId = gameObject.GetInstanceID()` существа с `TrailSpawner` (одна цепочка на экземпляр) + `source`.
- `TrailSpawner` при успешном броске: создаёт `TrackPoint` (время, payload, клетка, гекс) →
  `TrackFactory.Spawn` (визуал) → `TrackRegistry.Append(point, mark)` → точка в **конец** цепочки,
  получает `seq`, метка получает `Chain`.
- Разрыв (`breakBefore`): если существо выходило из зоны, телепортнулось или новая точка дальше
  `chainBreakDistance` (60 м) от прошлой. По разрыву «следующая метка» не перескакивает.
- Навигация: `TrackMark.NextInChain` / `PrevInChain`, `TrackChain.NextTowardHead` / `CollectTowardHead`.

## Очистка хвоста

- `TrailSpawner.pointLifetimeSeconds = 110` (на цепочку), дефолт реестра `TrackBootstrap.defaultPointLifetime = 110`.
- `TrackBootstrap.Update` → `TrackRegistry.TickCleanup(Time.time, cleanupInterval = 1 с)`.
- Каждый тик для каждой цепочки: с хвоста срезаются точки с `now - spawnedAt ≥ lifetime`, до первой «живой».
  Голова и всё новее не трогаются → цепочка тает с хвоста постепенно, а не целиком.
- GO срезанных меток уничтожаются (`Object.Destroy`) и снимаются с реестра. Пустые цепочки удаляются.
- Опция `maxChainPoints` (0 = выкл) — страховочный лимит, лишнее тоже режется с хвоста.
- Уже поставленные метки доживают свой срок, даже если существо ушло из зоны.

## Зона: гекс игрока + соседние

`TrackHexCulling.IsInActiveArea(pos)`:
- **Hex** (если есть `LocationStream`): тот же axial pointy-top гекс, что `LocationStream.WorldToHex`
  (размер `LocationStream.hexSize`). Зона = гекс игрока + **6 соседей** (axial-дистанция ≤ `hexRadius = 1`).
- **Grid fallback** (нет LocationStream, MapGrid готов): клетка `MapGrid.WorldToCell`,
  Чебышёв ≤ `gridRadius = 1` (клетка + 8 соседей).
- Нет игрока / нет ни гекса, ни MapGrid → **ничего не обрабатываем** (fail-safe).
- Игрок: `PlayerRegistry.ResolvePrimary()` → fallback `FindObjectOfType<PlayerMovement3D>()`.

Вне зоны: `TrailSpawner` не копит путь и не спавнит; `WolfTrackSensor` не сканирует и сбрасывает текущую метку.
Радиусы настраиваются на `TrackBootstrap` (`hexRadius`, `gridRadius`).

## Волки

1. В зоне — скан `TrackRegistry` (запах `smellRadius` 12 м **или** конус + `MapGrid.HasSightLos`).
2. Находка → `perception.ReportCue(pos, cueRadius≈2)` — Investigate без правок.
3. `SuggestedDirection` = facing сильной метки (как раньше); `ChainDirection` — к следующей метке цепочки.
4. `NearbyMarks` / `NextMarkInChain()` — метки по цепочке к голове (до `chainLookahead = 8`);
   для меток без цепочки — старый поиск по радиусу.

## Установка

Скопировать `.cs` в `C:\Users\XPC\Alan Fury\Assets\Alan_Fury\Tracks\`. Unity создаст `.meta` для новых
`TrackChain.cs` и `TrackHexCulling.cs`. Префаб не нужен, Bootstrap поднимается сам.

## Тест в Play Mode

1. Походить игроком — появляются отдельные `TrackMark_*` под `ScentTracks`.
2. Через ~110 с самые старые метки начинают исчезать по одной (с хвоста), новые остаются.
3. E у метки — текст расшифровки, возраст растёт.
4. Волк в соседнем гексе реагирует; волк дальше — нет и не оставляет меток.

## Дальше

- Навык осмотра вместо `inspectSkillStub`; олени (`Source.Deer`) не подключены.
- Конфликт E с `WitchLight.castKey` не снят.

# Починка системы оленей, фауны и звериных троп (2026-12-25)

## Что сделано

### 1. Спавн стада в гекс-стриме и без Pathfinder
- `Assets/Alan_Fury/Fauna/FaunaHerdManager.cs` (+145/−44):
  - `IsWorldReadyForSpawn()` определяет режим стрима (`locationStream.driveWorld` или `mapGrid.Streaming`) и стартует спавн сразу по готовности `MapGrid`, не зависая на 120 с в ожидании `Pathfinder.IsReady`.
  - В классическом режиме по-прежнему использует `Pathfinder` (`IsReady && ContainsWorld`), с fallback на `HeightMapGenerator.isGenerated + MapGrid`.
  - Добавлен `ClearHerd()`: контекстное меню `Spawn Herd Now` очищает старое стадо перед респавном и не плодит дубли.
- `Assets/Alan_Fury/Fauna/DeerTrailNetwork.cs` (+386/−54):
  - `ZoneAtCell(cx, cz)` переводит локальные индексы окна `MapGrid` в абсолютные координаты (`StreamOriginX + cx`, `StreamOriginZ + cz`) перед вызовом `LocationStream.ZoneAt`.
  - `CollectZoneCenters` сканирует всё активное окно равномерным шагом вместо раннего обрыва в одном углу; добавлен fallback-кольцо вокруг игрока/центра окна с отступом от заблокированных стволов, гарантирующий минимум 2–4 точки выпаса.
  - `SampleY` сначала читает `LocationStream.HeightAtWorld` / `MapGrid.streamGround.Height`, затем `HeightMapGenerator`.
  - `EdgeExitPoint` считает точное пересечение луча с границами текущего окна `MapGrid` + запас `beyondMeters` и сэмплирует высоту в конечной точке; добавлены `ContainsWorld` и `IsBlockedWorld`.
- `Assets/Alan_Fury/Fauna/DeerLocomotion.cs` (+51/−16):
  - `SnapToGroundSoft` использует аналитическую высоту через `trails.SampleY` (fallback — `RaycastNonAlloc` с игнорированием собственного `CharacterController` и дочерних коллайдеров) и смещает оленя через `_cc.Move`, а не прямым телепортом `transform.position`.
  - В `Stop()` добавлена гравитация (олени не зависают на выпасе); перед `_cc.Move` проверяется `_cc.enabled`.
- `Assets/Alan_Fury/Fauna/DeerBrain.cs` (+113/−31):
  - Когда `Pathfinder` недоступен или олень далеко, `MoveWithObstacleAvoidance` обходит стволы по feeler-лучам (±35°, ±70°, ±110°) и `MapGrid.IsMoveBlockedWorld`.
  - `TryDespawnIfOutside` работает в гекс-стриме через `trails.ContainsWorld` и страхует выход из `Leaving` по достижению `_leaveGoal` или таймауту вдали от игрока.

### 2. Цикл тропы после выпаса
- `DeerTrailNetwork.cs`: отслеживает индексы точек выпаса (`IsGrazeWaypoint(wpIndex)`).
- `DeerBrain.cs`: после окончания выпаса (`TickGraze`) `_wpIndex` двигается строго последовательно `(_wpIndex + 1) % WaypointCount`, не перескакивая промежуточные вейпоинты; `ApplyCohesion` ослабляет тягу к центру стада на подходе к точке выпаса, чтобы олени не промахивались мимо триггера.

### 3. Очистка Deer_001.prefab и безопасный fallback на капсулы
- `Assets/ithappy/Animals_FREE/Prefabs/Deer_001.prefab` (в `.gitignore`): удалены оба блока missing scripts (`guid: be2f4aa750c530144bd7219a00354c98` и `guid: b2c67ce836140b4479603ebcf944cddd`) и ссылки на них в `m_Component` корневого `GameObject`.
- `FaunaHerdManager.cs`: добавлена runtime-проверка `IsPrefabInstanceHealthy` (отсутствие `null`-компонентов и наличие активного `Renderer`); при битом префабе автоматически спавнится debug-капсула.

### 4. Физическая звериная тропа
- `DeerTrailNetwork.cs`:
  - В `Update()` отслеживается сдвиг окна `MapGrid` (`StreamOriginX/Z`) — при каждом сдвиге `StampAllTrailSegments()` автоматически перештамповывает флаг `OccupancyFlags.Road` по фактическим вейпоинтам тропы (только клетки внутри окна).
  - Добавлен процедурный визуальный меш вытоптанной тропы (`DeerTrailMesh`, лента по рельефу `SampleY + 0.06 м`, без коллайдера и отбрасывания теней, материал земли).

### 5. Реакция волков на оленей (Notice / ChaseStub) без правок скриптов волков
- Новый `Assets/Alan_Fury/Fauna/DeerWolfHuntStub.cs` (+205): автоматически вешается на `FaunaHerdManager`, периодически отслеживает `WerewolfBrain` / `WerewolfLocomotion` рядом со стадом, ведёт состояния `Idle → Notice (36 м) → ChaseStub (22 м)` с гистерезисом, троттленными логами, гизмо (жёлтый/красный) и вызовом `FaunaHerdManager.NotifyHuntNearby`.
- `Assets/Alan_Fury/Fauna/DeerPerception.cs` (+31/−1): добавлен `NotifyExternalThreat`, через который `FaunaHerdManager.NotifyHuntNearby` оповещает стадо в радиусе `huntAlertRadius` (45 м).

## Проверка
- Компиляция: Unity 2022.3.47f1 Roslyn `csc.dll` (Runtime 178 скриптов, 267 refs) — **0 ошибок, 0 предупреждений** в новых и изменённых файлах фауны.
- Скрипты волков (`VRAGI/Werewolf/`), следов (`Tracks/`), природы (`Nature/`) и анимаций игрока не трогались.
- Коммит не выполнялся; в Unity Play Mode не запускалось.

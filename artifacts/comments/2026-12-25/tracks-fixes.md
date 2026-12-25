# Следы / запах — правки по найденным проблемам (2026-12-25)

Проект: `C:\Users\XPC\Alan Fury`, ветка `main`. Коммита нет.
Не трогались: локомоция и стая волков, `WerewolfInvestigate`, природа, олени, анимации.

## Изменённые файлы
- `Assets/Alan_Fury/Tracks/TrackRegistry.cs` (+2/−2)
- `Assets/Alan_Fury/Tracks/TrackChain.cs` (+3/−3)
- `Assets/Alan_Fury/Tracks/TrackPoint.cs` (+15/−4)
- `Assets/Alan_Fury/Tracks/TrackFactory.cs` (+6/−0)
- `Assets/Alan_Fury/Tracks/TrackBootstrap.cs` (+58/−4)
- `Assets/Alan_Fury/Tracks/TrailSpawner.cs` (+24/−3)
- `Assets/Alan_Fury/Tracks/WolfTrackSensor.cs` (+188/−6)
- `Assets/Alan_Fury/Tracks/TrackMark.cs` (+72/−0)
- `Assets/Alan_Fury/Tracks/WolfTrails/WolfTrailReader.cs` (+1/−7)
- `Assets/Alan_Fury/Map/WolfSummonPoint.cs` (+1/−0)

Бэкап исходников до правок: `artifacts/backup-2026-12-25-tracks/`.

## 1. Следы живут до конца сессии
- `TrackRegistry.DefaultPointLifetime`: 110 → 0. `TrailSpawner.pointLifetimeSeconds`: 110 → 0. `TrackBootstrap.defaultPointLifetime`: 110 → 0.
- `TrackChain.TrimExpiredTail`: при времени жизни ≤ 0 точки по возрасту больше не срезаются (лимит `maxPoints`, если задан, работает как раньше).
- `TrackBootstrap.Update` больше не поднимает 0 до 1 с (`Mathf.Max(0f, …)`), и не подставляет время жизни в `TrailSpawner`, если оба значения ≤ 0.
- `TrackPoint.AgeHint`: при жизни до конца сессии возраст описывается по реальному времени (< 30 с «Совсем свежий», < 2 мин «Недавний», < 10 мин «Остывающий», дальше «Почти выветрился»).
- Смена сцены: `TrackBootstrap` теперь `DontDestroyOnLoad` и подписан на `SceneManager.sceneLoaded`. При загрузке сцены в режиме Single вызываются `TrackRegistry.ClearSession()` и новый `TrackFactory.ResetRoot()`, затем заново подключаются игрок, волки и олени. Раньше после перехода между сценами bootstrap пропадал, а статические реестр и корень фабрики оставались от прошлой сцены.
- Чтобы вернуть старое поведение, достаточно поставить `defaultPointLifetime` и `pointLifetimeSeconds` в 110.

## 2. Волки идут по цепочке следов
- Сделано внутри `WolfTrackSensor`, `WerewolfInvestigate` не менялся: он и так идёт к cue, который сенсор передаёт через `perception.ReportCue`.
- Пока волк не дошёл до текущей метки (ближе `cueRadius + arriveSlack` = 2 + 1,5 м, как порог «дошли» в Investigate), cue держится на ней и не перескакивает на соседние метки.
- Дойдя до метки, сенсор помечает её пройденной и переставляет cue на следующую метку к голове цепочки (`NextMarkInChain` / `CollectTowardHead`; для метки без цепочки — ближайшая из `NearbyMarks`).
- На голове цепочки cue один раз ставится на `headLeadMeters` = 6 м вперёд по `SuggestedDirection` (если след слабый — по направлению самой метки) и держится не дольше `headLeadSeconds` = 6 с. Потом сенсор перестаёт обновлять cue, и Investigate сам заканчивает осмотр и уходит.
- Пройденные метки хранятся в словаре на `visitedMemorySeconds` = 90 с и не выбираются заново, поэтому волк не крутится на одной метке. Если дальше по цепочке появилась новая метка, пройденная снова становится интересной.
- Новые поля сенсора: `followChain`, `arriveSlack`, `headLeadMeters`, `headLeadSeconds`, `visitedMemorySeconds`.

## 3. Следы реже и больше от окружения
- `TrailSpawner.sampleMeters`: 4 → 8 м. `baseChance` остался 0.07.
- Новое условие `requireEnvironmentInteraction` = true: полный шанс только там, где есть взаимодействие с окружением — труднопроходимая клетка (`MapGrid.GetCost` > 1,01, то есть кусты и корни), клетка с деревом или стволом (`Tree` / `TreeTrunk`) или клетка с укрытием (`HasSightCover`).
- На открытой ровной земле шанс умножается на `openGroundChanceMult` = 0,12, то есть следы там возможны, но редки.
- Тип взаимодействия (`Flatten` / `Drop` / `Break`) по-прежнему выбирается случайно и ничего в мире не меняет: настоящее изменение окружения потребовало бы правок природы, которые запрещены.

## 4. Приоритет клавиши E
- `TrackMark`: статические `TrackMark.PriorityMark`, `HasPriorityInteract()` и `HasPriorityTrackInRange()`. Раз в кадр выбирается одна ближайшая к игроку метка в своём радиусе осмотра, видимая и с данными. Классы следов лежат в глобальном пространстве имён, поэтому вызов — `TrackMark.HasPriorityInteract()`.
- `TrackMark.Update`: по E осматривается только эта ближайшая метка, а не все метки в радиусе сразу.
- `WolfTrailReader`: своя проверка `ScentMarkInReach()` заменена на `TrackMark.HasPriorityInteract()`. Позже другой бот дописал в этот файл осмотр охотничьих троп; проверка приоритета там сохранилась.
- `Map/WolfSummonPoint.cs`: добавлена строка `if (TrackMark.HasPriorityInteract()) return;` перед призывом стаи.
- `Map/CollectablePlant.cs` не трогала: его создаёт природа (`NaturePlacement` / `SpriteVegetationPlacer`), а природу трогать нельзя. Поэтому рядом с растением E по-прежнему может одновременно осмотреть след и собрать растение.

## 5. Source.Deer
- В `TrackBootstrap` добавлены `attachDeerTrail` = true, `AttachDeerTrackers()` (в `ApplyAll`, то есть и при периодическом поиске раз в `refreshSeconds`) и публичный `TrackBootstrap.RegisterDeer(GameObject)`.
- Олени находятся по компоненту `DeerBrain`, который `FaunaHerdManager` вешает на каждого оленя, включая отладочные капсулы. На них добавляется `TrailSpawner` с `source = Source.Deer`. Код оленей не менялся.

## Проверка
- Roslyn (dotnet, ссылки Unity 2022.3) по всем 214 скриптам проекта в текущем live-состоянии: 0 ошибок, 0 предупреждений, и с `UNITY_EDITOR`, и без.
- Unity открыт; в его логе была промежуточная ошибка в `WolfTrails/HunterTrailNetwork.cs` во время параллельной правки другого бота, к этим правкам она не относится. Текущее состояние компилируется без ошибок.
- В Play Mode не проверялось.

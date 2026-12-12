# Skamius: мозг напарника и спавнер (Skamius I, 2026-12-10)

## Что сделано
- `Assets/Alan_Fury/Player/Skamius/SkamiusBrain.cs` (новый) — мозг напарника: следует за Акером на 5–10 м, осматривается, готовится к бою (сам не атакует).
- `Assets/Alan_Fury/Player/Skamius/SkamiusSpawner.cs` (новый) — спавнит префаб Skamius рядом с Акером через 1 с после старта сцены.
- Акер, его префаб, сцены и существующие скрипты НЕ менялись. .meta создаст Unity.

## Как работает SkamiusBrain
- Регистрация: OnEnable → `PlayerRegistry.Instance.Register(transform)` (метод не статический; если реестра нет — создаёт объект PlayerRegistry, как NetworkPlayer). OnDisable/OnDestroy → `Unregister`. Регистрируется только когда найден Акер и ПОСЛЕ него в списке, иначе `PlayerRegistry.ResolvePrimary()` (им пользуются NpcPerception и скелеты) вернул бы Skamius. Если Акера в реестре нет — добавляет его туда первым (`registerAkerIfMissing`).
- Акер: ближайший из PlayerRegistry → тег Player → PlayerMovement3D, исключая себя и всё с SkamiusBrain. Переискивается каждые 0.5 с.
- Дистанция (плоская): >10 м — Approach (идёт к точке в comfortDistance=7.5 м от Акера; шагом, при >12.5 м бегом, при >16 м спринт); <5 м — TooClose (шагом по кругу и чуть наружу, меняет сторону раз в 3–6 с, пока не станет ≥6 м); 5–10 м — Hold (стоит, раз в 2–5 с либо оглядывается, либо переступает на 2–4 м, не выходя за 5.7–9.3 м).
- Взгляд: при опасности или оружии в руках (`HumanoidCombat.IsArmed`) — сканирует сектор ±110° каждые 0.7–1.6 с, в половине случаев смотрит на угрозу. Иначе: идёт — смотрит по ходу, стоит — иногда на Акера или в сторону. В спринте — по ходу.
- Опасность: раз в 0.3 с по списку `NpcPerception` (список пересобирается раз в 1.5 с): враг ближе 15 м, либо ближе 30 м и (IsLocked / SeesPlayer / Notice01 ≥ 0.15). Мёртвые (PlayerResources.IsDead), сам Skamius и Акер пропускаются.
- Бой: при опасности `combat.DrawSword()` (если не вооружён), спустя 8 с без опасности убирает `SheathSword()` — только если достал сам. Ни целей, ни атак, ни блока.
- Pathfinder: если в сцене есть и `IsReady`, и обе точки внутри сетки (`ContainsWorld`) — путь A* к точке подхода (перепрокладка раз в 0.75 с); нет пути / нет сетки — идёт напрямую. Для проверки проходимости коротких шагов — `IsWalkableWorld`.
- Ввод не читается. Движение: `HumanoidLocomotion.SetMove/SetFace` каждый кадр в LateUpdate (порядок исполнения −50, раньше мотора).

## Как повесить
1. Префаб Skamius.prefab: должны быть CharacterController, HumanoidLocomotion (+ HumanoidCombat, PlayerResources), на него — SkamiusBrain. Без PlayerMovement3D / CombatController3D / SpellController / PlayerTargeting и т.п. (читают клавиатуру) — при старте мозг пишет предупреждение, если найдёт такие.
2. В сцене: пустой объект `SkamiusSpawner` → компонент SkamiusSpawner → в `Skamius Prefab` перетащить префаб. Остальные поля по умолчанию (задержка 1 с, 4 м, угол 135°, один раз). Проверка без Play-старта: правый клик по компоненту → «Spawn now».
3. Если префаб уже стоит в сцене — спавнер не нужен, мозг сам найдёт Акера.

## Проверка
- Скомпилировано csc из Unity 2022.3.47f1 против Library/ScriptAssemblies/Assembly-CSharp.dll и UnityEngine: 0 ошибок, 0 предупреждений. В Unity/в игре не запускалось.

## Ограничения
- Префаб Skamius ещё не существует (делает другой бот) — не проверено, как он собран. Если на нём NetworkObject/NetworkPlayer, обычный Instantiate его в сети не заспавнит.
- Если оставить PlayerMovement3D, мозг перебьёт движение, но перекат/уклон по клавишам останутся.
- Враги, не имеющие NpcPerception (чистые WerewolfPerception без NpcPerception) как опасность не видны.

---

## Дополнение: Skamius не появлялся при Play (Skamius I, 2026-12-10 23:40)

### Что было не так
1. **Акера в SampleScene нет до Host.** На сцене Player не стоит: он создаётся NetworkManager только после `StartHost` (кнопка Host / клавиша H в `NetworkBootstrap`). Прошлый спавнер ждал Акера всего 10 с и сдавался с предупреждением, поэтому Skamius не создавался.
2. **Спавнер не был на сцене** (на момент Play в открытой сцене его не было — в файл `SampleScene.unity` он попал позже, 23:11, пока сцена открыта в Unity).
3. **SkamiusBrain на `Skamius.prefab` не был повешен** (в 23:11 его добавил другой бот; повторно я его не добавлял).
4. Мелочи: высота спавна считалась как «земля + 0.2» для пивота в центре капсулы (корень Skamius: CharacterController height 2, center 0 → капсула уходила в землю); земля могла ещё не успеть построиться (стриминг).

### Что исправлено (SkamiusSpawner.cs, SkamiusBrain.cs не менялся)
- Автосоздание: `[RuntimeInitializeOnLoadMethod(AfterSceneLoad)]` + подписка на `SceneManager.sceneLoaded`. Если на сцене нет ни `SkamiusSpawner`, ни `SkamiusBrain`, создаётся «SkamiusSpawner (auto)» (DontDestroyOnLoad). Сцену править не нужно; если спавнер на сцене уже есть — второй не создаётся.
- Префаб: поле `skamiusPrefab` → в редакторе `AssetDatabase.LoadAssetAtPath("Assets/Alan_Fury/Player/Skamius/Skamius.prefab")` → `Resources.Load("Skamius")`. (Для билда положить префаб в Resources или назначить в поле на сцене.)
- Акер: ждёт БЕЗ таймаута, опрос каждые 0.5 с (PlayerRegistry → тег Player → PlayerMovement3D, напарники исключены). В Console каждые 5 с (потом 30 с) «жду Акера… в SampleScene он появляется после Host».
- Меню/загрузочные сцены: там Акера нет — спавнер просто ждёт; на каждой новой сцене (Single) автоспавнер перезапускается, на сцену со спавнером без автосоздания — создаётся новый.
- Земля: ждёт до 5 с, пока под точкой появится коллайдер; высота = земля − смещение подошвы капсулы префаба + 0.1; Акер и напарники в лучах игнорируются; Pathfinder проверяет проходимость и подбирает другой угол.
- Не создаёт, если уже есть Skamius на сцене; не создаёт на чистом клиенте сети (только Host/одиночка); если на префабе вдруг нет SkamiusBrain — добавляет при создании.
- Логи `[SkamiusSpawner]`: bootstrap → создан/уже есть → префаб загружен → жду Акера → Акер найден → Skamius создан в (x,y,z).

### Проверка
- csc Unity 2022.3.47f1 против Assembly-CSharp.dll и UnityEngine/UnityEditor.CoreModule: без `UNITY_EDITOR` и с `-define:UNITY_EDITOR` — 0 ошибок (только CS0436 — в Assembly-CSharp уже лежит прошлая версия тех же файлов). В Unity не запускалось.

### Что будет при Play
Console: `[SkamiusSpawner] bootstrap…` → спавнер уже есть/создан → через 1 с «префаб загружен» → «жду Акера» (пока не нажат Host/H) → «Акер найден» → «Skamius создан в …» рядом с Акером (4 м, сзади-сбоку). Если после Host Skamius не виден — смотреть Console по префиксу [SkamiusSpawner].

---

## Дополнение 2: MissingReferenceException на skamiusPrefab (Skamius I, 2026-12-10 23:40)

### Лог
`MissingReferenceException: The variable skamiusPrefab of SkamiusSpawner doesn't exist anymore.` в `FootOffset` (стр. 304) ← `FindSpawnPosition` ← `SpawnRoutine` (стр. 188). Перед этим: bootstrap, «спавнер уже есть», «Акер найден: Player(Clone)».

### Причина
- GUID в `SampleScene.unity` у поля `skamiusPrefab` = `68c2a660eab6427ab01e52073d2cf72e`, совпадает с `Skamius.prefab.meta`. Скрипт спавнера в сцене = `SkamiusSpawner.cs.meta` (`7f129c21…`). На диске ссылки правильные; в открытом Unity (сцена открыта) в памяти могла быть битая ссылка (Missing) — Unity показывает это только в инспекторе.
- В коде `ResolvePrefab()` проверял `skamiusPrefab != null`. У «Missing»-ссылки Unity эта проверка должна давать false, но ссылка прошла дальше как локальная `prefab` и упала в `prefab.GetComponent<CharacterController>()` без какой-либо защиты. Точная причина, почему проверка не отсекла её, по логу не видна; в любом случае код не был защищён от исключения при обращении к объекту.

### Исправление (`SkamiusSpawner.cs`)
- `IsValidPrefab(go)`: `ReferenceEquals` null → false; `try { if (!go) return false; go.name; go.transform; } catch → false`.
- `ResolvePrefab()`: кэш `_resolvedPrefab` → поле инспектора (через IsValidPrefab; если битое — предупреждение и `skamiusPrefab = null`) → редактор: `AssetDatabase.LoadAssetAtPath("Assets/Alan_Fury/Player/Skamius/Skamius.prefab")`, затем `AssetDatabase.FindAssets("Skamius t:Prefab")` → `Resources.Load` ("Skamius", "Player/Skamius/Skamius", "Skamius/Skamius").
- Префаб перепроверяется перед поиском земли и перед `Instantiate`; `FootOffset` при недоступном префабе возвращает 1 м; `Instantiate` в try/catch. Если префаб не найден — повтор через 2 с, без падения.
- Сцену и префаб не трогал. SkamiusBrain на `Skamius.prefab` есть (guid `6c1f0b96…` = `SkamiusBrain.cs.meta`), в списке компонентов корня Skamius.

### Проверка
csc Unity 2022.3.47f1: без `UNITY_EDITOR` и с `-define:UNITY_EDITOR` — 0 ошибок. В Play не запускалось.

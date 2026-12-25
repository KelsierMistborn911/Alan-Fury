# Баньши — интеграция и территория (1 гекс)

## Запрос
Интегрировать баньши в локальный проект Alan Fury: скрипты в `Assets/Alan_Fury/Banshee/`, территория в один гекс (маркер `BansheeDenPoint` + отметка в `RegionLayout` / `LocationStream`), наземное перемещение, ближний бой через `HumanoidCombat` (`TryHoldAttack` / `TryLightForm`), круговой и конусный крик с учётом укрытий `MapGrid` (`Full` глушит, `MaxHeight` режет) и блока щитом, расчёт крика только в момент каста (не в `Update`).

## Что сделано
Готовых файлов баньши в `artifacts/буфер/` и `artifacts/scripts/` не было — скрипты созданы с нуля под текущие API проекта.

### Новые файлы
- `Assets/Alan_Fury/Banshee/BansheeDenPoint.cs` (+237/−0): маркер территории одного гекса (аналог `WolfDenPoint`), берёт `RegionLayout.BansheeHex` (или `customHex`), проверяет границы гекса + буфер `aggroMargin` (20 м), подбирает наземные точки патруля, при заданном `bansheePrefab` спавнит баньши через `SpawnSafety`.
- `Assets/Alan_Fury/Banshee/BansheeScream.cs` (+316/−0): круговой спец-крик (R=16 м, КД 14 с) и конусный крик (R=22 м, полуугол 32°, КД 7 с). Без `Update()` — трассировка `MapGrid.SupercoverLine` и проверка `MapGrid.SightCoverMode` (`Full` → 0, `MaxHeight` → ×0.45 до пола ×0.25) и направленного блока щитом (×0.35) / оружием (×0.65) выполняются строго в момент каста.
- `Assets/Alan_Fury/Banshee/BansheeBrain.cs` (+533/−0): состояния `Patrol → Chase → Melee / CastingScream → ReturnHome`, ходьба по земле через `HumanoidLocomotion` + `Pathfinder`, ближний бой через `HumanoidCombat.TryHoldAttack` / `ReleaseAttack` и `TryLightForm` (`SlashLeft` / `SlashRight` / `Thrust`), телеграф и разовый вызов криков.

### Изменённые файлы
- `Assets/Alan_Fury/Map/RegionMap/RegionHexMap.cs` (+32/−0): в `RegionLayout` добавлены `BansheeHex`, `BansheeSuper`, детерминированный выбор `PickBansheeHex()` без влияния на RNG существующих мест, `IsBansheeHex(q, r)` и подпись `"территория баньши"` в `KindAtTerrain`.
- `Assets/Alan_Fury/Map/LocationStream.cs` (+5/−0): в `OnDrawGizmos` добавлены подпись `"баньши"` и фиолетовая граница гекса `RegionLayout.BansheeHex`.

### Гекс при сиде по умолчанию (seed = 42)
`seed=42 shift=1 Howling=(-1,0) HowlingCenterSmall=(-2,-1) BansheeHex=(-4,-1) BansheeSuper=(-2,0)`

### Копии и бэкапы
- Бэкап: `artifacts/backup-2026-12-25-banshee/`
- Буфер: `artifacts/буфер/` и `artifacts/буфер/banshee/`
- Компиляция: Unity 2022.3.47f1 Roslyn `csc.dll` — 0 ошибок, 0 предупреждений в новых/изменённых файлах (Runtime 175 скриптов, Editor 180 скриптов).

# Настройка следов (scent / tracks) — 28.11.2026

Коротко по запросу: следы реже, индикатор не наклоняется при отдалении, пин/подпись/линия быстрее гаснут.

Play Mode не запускался. Компиляция: `CheckTracks.csproj` против сборок Unity 2022.3 / Assembly-CSharp-зависимостей — 0 ошибок, 0 предупреждений (только исходники `Alan_Fury`). Git: не коммитил.

## Файлы

Изменены (live `Assets/Alan_Fury/Tracks/`):

- `TrailSpawner.cs`
- `TrackMark.cs`
- `TrackChainVisual.cs`

Прочитан, не менялся: `TrackFactory.cs` (поворот метки уже только по Y). Префабы и сцены не трогал.

Копии: `artifacts/буфер/tracks-scent/` (корень и `Assets/Alan_Fury/Tracks/`).

## Было → стало

### 1. Реже появляются — `TrailSpawner.cs`

- `baseChance`: было `0.18` → стало `0.07`.
- `sampleMeters` оставлен `4` (главный рычаг — шанс).

Если на компоненте в инспекторе всё ещё 0.18, Unity сериализует старое значение и перебивает дефолт скрипта. Тогда поставь `baseChance = 0.07` на префабе/объекте вручную.

### 2. Не гнутся и не наклоняются — `TrackMark.cs`

- Было: билборд `TrackIndicator` (пин, ножка, TextMesh) смотрел на камеру полностью (`LookRotation(toCam)`), из-за pitch/roll ножка заваливалась, когда игрок отбегал.
- Стало: направление на камеру проецируется на XZ, `Quaternion.LookRotation(..., Vector3.up)` только вокруг мирового Y. Мировая ротация, родитель метки пин не наклоняет.

### 3. Быстрее гаснет визуал — `TrackMark.cs` + `TrackChainVisual.cs`

Новые поля `TrackMark`:

- `indicatorHideDistance` = `7` м
- `fadeOutSeconds` = `0.25` с (гашение при отдалении)

Пин, ножка и подпись гаснут за 0.25 с, если игрок дальше 7 м. Появление при подходе — как раньше, через `fadeSeconds` (0.4 с). Земляное пятно и акцент не трогаются (следы на земле остаются). Осмотр [E]: `triggerRadius` = 3.5 м без изменений.

`TrackChainVisual`:

- `lineFadeSeconds`: было `0.4` → стало `0.25`. Линия берёт альфу из `TrackMark.IndicatorAlpha` (тот же порог 7 м).
- Линия по-прежнему плоско на земле: `lineFlat = true`, `LineAlignment.TransformZ` (не View к камере).

## Как крутить

- Частота следов: `TrailSpawner.baseChance` (реже — меньше), запасной рычаг — `sampleMeters`.
- Когда гаснет пин/подпись/линия: `TrackMark.indicatorHideDistance`.
- Скорость гашения: `TrackMark.fadeOutSeconds` и `TrackChainVisual.lineFadeSeconds`.
- Скорость появления индикатора: `TrackMark.fadeSeconds`.

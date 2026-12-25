# Интеграция системы отрядов скелетов и субтитров (2026-12-25)

Интегрированы скрипты отрядов скелетов (стратегия-стиль) и UI-субтитров в проект `Assets/Alan_Fury/`, устранены ошибки компиляции и логические недочёты.

## Файлы
- `Assets/Alan_Fury/VRAGI/Skeletons/SkeletonSpearmanBrain.cs` (новый, +257 строк) — копейщик отряда: слот без Pathfinder, атака по приказу, одиночный режим после `Disband`.
- `Assets/Alan_Fury/VRAGI/Skeletons/SkeletonSquad.cs` (+288/−43) — лучники и копейщики (по 20), приказы `OrderMarching`, `OrderBattle`, `DesignateTarget`, `OrderVolleyMode`, `OrderAttackMode`, авто-залп, авто-атака, 3D-звук команд и субтитры.
- `Assets/Alan_Fury/VRAGI/Skeletons/SkeletonArcherBrain.cs` (+2/−6) — `TickSlot` без `Pathfinder`.
- `Assets/Alan_Fury/VRAGI/Skeletons/SkeletonBrain.cs` (+12/−9) — капитан использует новые приказы отряда.
- `Assets/Alan_Fury/UI/SubtitleSystem.cs` (новый, +103 строки) — субтитры по центру внизу, `SubtitleSystem.Show(string)` с авто-созданием.

## Что исправлено при интеграции
1. **`SkeletonBrain.cs`:**
   - Заменён удалённый вызов `squad.SetThreat(CurrentTarget)` (ошибка CS1061) в `CommandEngage` на `squad.DesignateTarget(CurrentTarget)` и убран дублирующий вызов в `TickCaptain`.
   - `IsCaptain` расширен с `squad.HasArchers` на `squad.HasArchers || squad.HasSpearmen`, чтобы рыцарь с одними копейщиками (или после гибели лучников) продолжал командовать отрядом.
2. **`SkeletonSpearmanBrain.cs`:**
   - Заменён невалидный вызов `combat.TryHoldAttack(false)` (ошибка CS1501) в `TickAttack` и `TickBroken` на наведение (`CommandTarget`, `AimDirection`) и `combat.TryThrust()`, с обновлением кулдауна при успешном старте удара.
3. **`SkeletonSquad.cs`:**
   - В `OrderMarching`, `OrderBattle`, `DesignateTarget`, `OrderVolleyMode`, `OrderAttackMode` добавлена защита от спама звука и субтитров каждый кадр: `PlayVoice` срабатывает только при реальной смене состояния/цели.
   - В `OrderMarching` добавлены сброс `Threat`/`_volleyMode`, возврат копейщиков в строй (`OrderHold`) и построение маршрута при пустом `_route`; в `OrderBattle` — немедленный разворот `Forward` к уже заданной цели.
   - В `Bind` проверка `_archers.Count == 0 && _spearmen.Count == 0` предотвращает повторный спавн при `archerCount == 0`.
   - В `AllInSlots` копейщики в режиме `Mode.Attack` не блокируют `FormationReady`, чтобы лучники могли продолжать залпы во время атаки копейщиков.
4. **`SubtitleSystem.cs`:**
   - Шрифт переведён на `LegacyRuntime.ttf` с откатом на `Arial.ttf` (совместимость с Unity 2022.3).
   - Добавлен `OnDestroy` со сбросом `Instance`.

## Субтитры команд
- Походный (`OrderMarching`): «Леденящий душу вой. Команда на незнакомом языке.»
- Боевой (`OrderBattle`): «Резкий клич. Команда на незнакомом языке.»
- Цель (`DesignateTarget`): «Низкий рык. Команда на незнакомом языке.»
- Залп (`OrderVolleyMode(true)`): «Короткий свист. Команда на незнакомом языке.»
- Атака (`OrderAttackMode(true)`): «Гулкий вой. Команда на незнакомом языке.»

## Проверка
- Roslyn (`dotnet build Check.csproj`): 0 ошибок и 0 предупреждений по всем 5 файлам (осталась только старая ошибка `ProPixelizer` `cameraDepthTarget`).
- Копии в буфере: `artifacts/буфер/Skeleton/` (4 скрипта) и `artifacts/буфер/SubtitleSystem.cs`. SHA256 совпадает.
- Волки (`VRAGI/Fury/`), `Tracks/` и `Fauna/` не трогались. Коммита нет.

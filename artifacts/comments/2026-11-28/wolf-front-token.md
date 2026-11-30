# Токен фронта: волк без токена не лезет вплотную (2026-11-28)

## Запрос (t13u)
Волк без токена фронта не должен подходить вплотную / в клинч и не должен стоять рядом в ожидании. Все без токена остаются в кольце (Surround / Orbit): либо отходят, либо делают внеочередной удар, если есть возможность. Но без клинча. Яростный без токена раньше стоял около 1.2 м и ждал — убрать. Если токен потерян на подходе — отойти на кольцо; начатый удар или хватка доигрываются.

## Как было
- Токен (`WerewolfPackManager.UpdateFrontToken`) переходит между двумя слотами атаки каждые 1.25 с. Орбита токен не берёт.
- Без токена `MayAttackNow` не пускал бить (кроме трусливого), но волк оставался в фазе Engage/Arc. Ряд мест вёл его к игроку независимо от токена:
  - `TickArc` обходил игрока на дистанции удара (у ярости — на дистанции клинча) без проверки токена;
  - `LooseFlank` отодвигал его от игрока медленно (шагом), поэтому он стоял близко;
  - потеряв токен на подходе, он не уходил.
- Токен мог уйти посреди серии (серия длиннее 1.25 с).

## Что теперь
Волк без токена (кроме трусливого, у которого свои правила) = «безтокенный»:
- Держит кольцо: если игрок ближе `SafeDistance`, отходит на дальнее кольцо бегом (`RingBackOff`, общий с трусливым). В `LooseFlank` и `TickOrbit`.
- Потерял токен в дуге между ударами (`TickArc`) → сразу `EnterRetreat`, уходит на кольцо. Удар, который уже идёт, и хватка доигрываются (мозг не двигает волка, пока `combat.IsBusy`).
- Внеочередной удар (`CanAttackOutOfTurn`) — один свип с края досягаемости, без укуса, прыжка и хватки, потом сразу отход. Условия:
  - включено `outOfTurnAttacks`;
  - не чаще `outOfTurnCooldown` (4 с);
  - хватает стамины на свип;
  - есть возможность: игрок только что отмахал (окно `opportunityWindow`) ИЛИ волк зашёл со спины (`specialBehindAngle`). Это правило можно выключить: `outOfTurnNeedsOpening`.
  - Решив бить, идёт к цели `outOfTurnCommitTime` (1.5 с) и в это время не отступает.
- Клинч (`ClinchStandPoint`, дуга у клинча, `TryRageClinchAttack`: укус/прыжок-хватка) только у держателя токена (`HasFrontRight`). Яростный без токена больше не встаёт на 1.2 м.
- Средние (Tense/Aggressive) без токена: то же — кольцо, либо внеочередной свип.
- Трусливый: как прежде (кольцо, редкий свип с отходом).

## Токен не теряется посреди серии
- `WerewolfPackManager.UpdateFrontToken`: если держатель токена в середине серии (`IPackAgent.IsMidSeries` — новое свойство), токен не отбирается ещё до `frontTokenMaxExtend` (2.5 с) сверх `frontTokenHold`. Потом отбирается в любом случае.
- `WerewolfAttackBrain.IsMidSeries` = «держит токен и первый удар серии уже нанесён» (`_seriesActive`). Сбрасывается при отходе, смене роли и входе в новый заход.

## Файлы
- `Pack/WerewolfAttackBrain.cs`: новые поля `outOfTurnAttacks`, `outOfTurnNeedsOpening`, `outOfTurnCooldown`, `outOfTurnCommitTime`; свойства `IsMidSeries`, `HasFrontRight`, `IsTokenless`; методы `CanAttackOutOfTurn`, `RingBackOff` (был `SkittishBackOff`); правки `MayAttackNow`, `TryAttackByDistance`, `TickEngage`, `TickArc`, `CloseInForAttack`, `EnterArc`, `EnterRetreat`, `EnterEngage`, `SetRole`.
- `Pack/WerewolfPackManager.cs`: в интерфейс `IPackAgent` добавлено `IsMidSeries`; поле `frontTokenMaxExtend`; условие в `UpdateFrontToken`. Чужие незакоммиченные правки этого файла не затронуты.

## Не менялось
`WerewolfSurroundBrain.cs`: его кольцо 20–32 м (minDistance 20, preferredDistance 32) безтокенным атакующим не мешает: они ему не подчиняются, пока в роли Attack. Скачки minDistance/preferredDistance — отдельная тема, не трогала. Префаб не менялся.

## Как проверить
Ярость без токена: не стоит вплотную, уходит на кольцо; с токеном — вплотную, кусает/хватает. Вне очереди бьёт один свип после вашего удара или со спины и сразу уходит.

---

## Исправление ошибки компиляции (t14u)
**Ошибка:** `WerewolfAttackBrain.cs(37,51): error CS0535: 'WerewolfAttackBrain' does not implement interface member 'WerewolfPackManager.IPackAgent.CanRotateRole'`.

**Причина:** моя опечатка в правке токена. Когда я вставляла `IsMidSeries`, `HasFrontRight` и `IsTokenless` перед `CanRotateRole`, у строки объявления потерялся символ `>`: вместо `public bool CanRotateRole =>` получилось `public bool CanRotateRole =`. Это превратило свойство в поле, и интерфейс остался без реализации. Менеджер и чужие изменения тут ни при чём.

**Исправление** (Pack/WerewolfAttackBrain.cs, +1 строка к прошлой версии):
```csharp
public bool CanRotateRole =>
    IsAlive
    && !IsMidSeries
    && (combat == null || !combat.IsClinging)
    && (combat == null || !combat.IsBusy || _role == WerewolfPackManager.PackRole.Orbit);
```
Прежняя логика сохранена. Добавлено `!IsMidSeries`: пока волк держит токен посреди серии, менеджер не сдвигает его по слотам и в Орбиту (это и было целью токен-правки «не крутить посреди серии»).

**Проверка:** все члены `IPackAgent` реализованы (Transform, IsAlive, HealthPercent, Fear01, SetRole, CanRotateRole, IsMidSeries, SetAttackToken, AddAggression, OnPackPanic). Для проверки я установила на бокс .NET SDK и скомпилировала Roslyn'ом все 181 скрипт Assets (кроме папок Editor) с DLL Unity 2022.3.47. Ошибку CS0535 воспроизвела на старой версии и подтвердила, что с исправлением она уходит. Остаётся одна ошибка, не связанная с волками: `ProPixelizer/SRP/ProPixelizerPixelizationPass.cs(352): 'cameraDepthTarget' does not exist` (несовпадение версии URP, не из моих файлов). В других моих файлах (смерть, настроение, токен: WerewolfBrain, WolfDuty, WerewolfCombat, WerewolfLocomotion, WindupIndicator, WerewolfAttackBrain, WerewolfPackManager) ошибок нет.

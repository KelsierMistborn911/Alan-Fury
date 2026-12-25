# Критические фиксы систем оборотней (стая, локомоция, бой, восприятие)

Дата: 25.12.2026. Коммит не делался.

## Что исправлено

### 1. Кольцо окружения (`WerewolfSurroundBrain.cs`, +12/−3)
- **Было:** условие `dist > minDistance` (20 м) перехватывало всю полосу `minDistance..preferredDistance` (20–32 м) и гнало волка в лоб на игрока; при `dist < minDistance` волк сразу отскакивал в `Retreat`, из-за чего волки дёргались туда-сюда через границу 20 м и никогда не кружили в секторах.
- **Стало:** добавлен гистерезис догона (`_chasing` включается при `dist > preferredDistance + 1.5`, выключается при `dist <= preferredDistance - 1.5`). Внутри 20–32 м работают `Hold` и `Circle` по назначенным секторам; выход из `Retreat` — с запасом (`minDistance + 2`).

### 2. Прыжок-хватка и прерывание (`WerewolfCombat.cs`, +46/−5)
- **Было:** `TryLatch()` не проверял дистанцию (хватал с 6–8 м) и жива ли цель, позволял двум волкам вцепиться в одну жертву (при отцеплении первый сбрасывал `HumanoidLocomotion.ClearClingPartner` у второго), урон прыжка (`jump.damage`/`jump.stagger`) не проходил, а прерывание ударом в воздухе (`InterruptFromHit`) оставляло фазу `Active`.
- **Стало:** в `TryLatch` добавлены проверка дистанции (`latchReach = max(jump.range + jump.radius, clingHoldDistance + 1.2)`, проверка по Y), проверка `IDamageable.IsAlive` и защита `FindClingingTo(victim)`. При удачной хватке один раз наносится удар приземления (`jump.damage`/`jump.stagger`, `DamageKind.Blunt`), а первый укус `Gnaw` сдвинут на полный `clingGnawInterval`. Если хватка не сработала — вызывается `FireHitbox(_def)`. В `InterruptFromHit` прерывание в воздухе переводит прыжок в `Recover` и сбрасывает `_jumpAirborne`. В `Phase.Windup` добавлена null-проверка `perception`/`locomotion`.

### 3. Роль `Occupation.Patrol`, слоты, токен и переходы (`WerewolfPackManager.cs`, +139/−58)
- **`AssignOccupations`:** в мирной фазе помимо ~20% охотников теперь назначаются патрульные внешних гексов (до `patrolSlots`, ~50% оставшихся не-альфа волков, существующие патрульные сохраняют свой гекс). В фазе `Hunt` `retinueNeed` больше не съедает 100% стаи — часть волков резервируется под `Occupation.Patrol`.
- **Abstract/Live и пул:** убран двойной вызов `duty.AdvanceAbstract()` в `AdvanceOne` (осталась только синхронизация `virtualPosition`, движение каждый кадр ведёт `WolfDuty.Update`). В `PlaceOnPatrol` после телепорта вызывается `Physics.SyncTransforms()` и восстанавливается `CharacterController.enabled`, если волк `live`. В `AdvanceVirtual` добавлен фильтр `record.mode != PresenceMode.Virtual`. В `CollapseIntoDen` вызывается `duty.SetLive(false)` перед `SetActive(false)`; в `MaterializeOneResting` при `t == null` уменьшается `restingCount`.
- **Две цели (токен и прыжок):** `UpdateFrontToken` разделён на два независимых токена (группа Акера и группа Скамиуса). `RequestJump` теперь сравнивает только активных атакующих по той же цели и отдаёт приоритет фронтальному волку, а не стоящему за спиной.

### 4. Производительность `DrawSight` (`NpcPerception.cs`, +17/−5; `WolfDuty.cs`, +4/−0)
- **Было:** `DrawSight` крутился в `Update()` у каждого живого волка (включая билды) с полным обходом клеток `MapGrid` и тысячами `Debug.DrawLine` на кадр.
- **Стало:** `DrawSight` и его вызов в `Update` обёрнуты в `#if UNITY_EDITOR`; в Play-режиме выключен по умолчанию (`drawPlayDebugLines = false`) и без тяжёлого обхода сетки. В `OnDrawGizmos` рисуется только контур конуса, а сетка `MapGrid` — только в `OnDrawGizmosSelected`. `WolfDuty.DrawFarCircle` также обёрнут в `#if UNITY_EDITOR`.

### 5. Мёртвый волк (`WerewolfLocomotion.cs`, +23/−4)
- **Было:** `StopForDeath()` не сбрасывал `_vaulting`, `IsClinging`, `_stanceTimer` и `IgnorePlayerCollision(false)`, а в `LateUpdate` ветки `_vaulting`/`IsClinging` шли до `_deadStop`. `TickClingHold` работал без гравитации.
- **Стало:** `StopForDeath()` полностью очищает перелаз, хватку, смену стойки и коллизию с игроками; в `LateUpdate` ветка `_deadStop` вынесена первой (только гравитация к земле); в `OnControllerColliderHit` добавлен ранний выход по `_deadStop`; в `TickClingHold` добавлена гравитация.

### 6. Эхо воя и GC (`WerewolfHowl.cs`, +6/−4)
- В `Hear` убран ответ `Rally` на чужой `Rally` (устранено бесконечное эхо по стае).
- В `EnsureCdArray` длина enum кэшируется статически (`TypeCount`), убраны покадровые аллокации `Enum.GetValues`.

## Проверка
- Roslyn `dotnet build /workspace/compile-check/Check.csproj --no-restore` (Runtime и `UNITY_EDITOR`): 0 новых ошибок (осталась только старая `ProPixelizer` `cameraDepthTarget`).
- Копии всех 7 скриптов: `artifacts/буфер/` (SHA256 совпадает с `Assets/`).
- В Unity Play ещё не проверялось.

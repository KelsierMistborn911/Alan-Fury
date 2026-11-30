# Обработка смерти волков (2026-11-28)

## Запрос (t11u)
Сделать «традиционную» обработку смерти: мёртвый волк полностью останавливается и больше ничего не делает.
Единая точка смерти, выключение мозгов, остановка движения, гашение атаки/замаха, проверки «жив», комментарий и копии в буфер. Без коммита.

## Почему волк «жил» после смерти
При смерти выключались только бой, окружение и сам AttackBrain. Обычный WerewolfBrain, WolfDuty, патруль, проверка следа, вой и восприятие продолжали работать. Brain сам вёл тело к игроку. Локомотив выполнял любой MoveTo и ставил бег. Замах и хитбокс зависали.

## Единая точка смерти
`WerewolfAttackBrain.HandleDeath()` (подписан на `WerewolfStats.OnDeath`). Расширена, новой точки не заводила.
Порядок: убрать из стаи → оборвать атаку → выключить мозги → остановить тело → анимация смерти.

## Что изменилось (файл, метод: было → стало)

**Pack/WerewolfAttackBrain.cs** (+35/−6)
- `HandleDeath`: было — выключались Combat, Surround, AlphaStalker и сам мозг; стало — по порядку:
  1. Unregister из стаи (как и было);
  2. `combat.CancelAll()` и только потом `combat.enabled = false`;
  3. выключаются (если есть на объекте): SurroundBrain, WerewolfBrain, WolfDuty, WerewolfHuntPatrol, WerewolfInvestigate, WerewolfHowl, WerewolfAlphaStalker, NpcPerception, WindupIndicator, сам AttackBrain;
  4. `locomotion.StopForDeath()` и потом `PlayDeath()`.
- Новый `DisableIfPresent<T>()` — безопасно выключает компонент, если он есть.

**WerewolfLocomotion.cs** (+30/−3)
- Новый флаг `_deadStop`, свойство `IsDeadStopped`, метод `StopForDeath()`: сбрасывает приказ на движение, скорость, импульс шага, прыжок, шаг-контроллер; ставит анимации Run=false, Speed=0, Gait=0.
- `MoveTo`: было — всегда выполнялся; стало — `if (_deadStop) return false;`.
- `Leap`: стало — `if (_deadStop) return;`.
- `LateUpdate`: `active` теперь `!_deadStop && ...`; Run и Speed не ставятся, если `_deadStop`.
- Локомоция и CharacterController остаются включёнными: гравитация держит тело на земле, скорость нулевая.

**WerewolfCombat.cs** (+14/−0)
- Новый `CancelAll()`: `melee.Stop()`, `hitbox.Deactivate()` (гасит телеграф и зону), `EndCling()`, фаза → Idle, таймер 0, прыжок и серия сброшены.
- `OnDisable`: если волк мёртв — вызывает `CancelAll()` (это же исправляет зависший замах у альфы при её бегстве).

**WerewolfBrain.cs** (+6/−0)
- `Update`: в начале `return`, если `WerewolfStats.IsAlive == false`.

**WolfDuty.cs** (+6/−0)
- `Update`: в начале `return`, если волк мёртв. `SetLive(false)` специально НЕ вызываю — он прячет все рендереры, труп бы исчез.

**WindupIndicator.cs** (+6/−0)
- Новый `OnDisable`: прячет знак замаха (раньше при выключении он мог остаться гореть).

## Альфа (бегство и исчезновение)
У альфы нет AttackBrain, `HandleDeath` для неё не вызывается. Она по-прежнему идёт через `WerewolfAlphaStalker.BeginVanish`, который сам выключает все скрипты, кроме локомоции/восприятия/статов/границы карты.
Флаг `_deadStop` у альфы не ставится, поэтому её локомотив двигается как раньше. Единственное, что добавлено для неё: при выключении боя замах/хитбокс гасятся, а знак замаха прячется.

## Не менялось
Tracks/, Fauna/, PackManager, префабы. Коммита нет. Оригиналы на боксе: /workspace/death-fix/*.original.

## Копии
Скопированы в artifacts/буфер/ (старые копии с теми же именами перезаписаны): WerewolfAttackBrain.cs, WerewolfBrain.cs, WerewolfLocomotion.cs, WolfDuty.cs, WerewolfCombat.cs, WindupIndicator.cs.

## Как проверить в Unity
Убить волка (в фазе замаха и в беге): он должен упасть и лежать, знак замаха пропадает, к игроку не идёт, не бьёт. Alpha: по-прежнему убегает и исчезает.

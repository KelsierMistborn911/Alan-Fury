# Поза LOW на бегу/спринте с мечом

**Запрос:** при беге (gait 2) и спринте (gait 3) с мечом в руке включать ту же заднюю позу, что при заряде тяжёлой (Low / Stance=2). При шаге/остановке — обычная логика (Mid в бою / Neutral вне).

## Код
- Player/Combat/PlayerStance.cs: поле _runPose, свойство RunPose, метод TickRunPose(bool want). Пока want=true — каждый кадр пишет в аниматор Stance=2; при выключении пишет обратно Current. Логическая Current не меняется: таймер High/Low -> Mid позу на бегу не сбивает, атаки с бега не получают бонусов «из Low».
- Humanoid/HumanoidCombat.cs: после stance.Tick(...) вызов stance.TickRunPose(WantsRunPose()); новый метод WantsRunPose(): IsArmed, !ForcePeace, нет атаки/заряда/подхода (IsInAttackPipeline), нет блока, не крадётся, не перекат/уклон, CurrentGaitLevel >= 2 и CurrentSpeed > 1.

## Аниматор AKER_A_K.controller, слой UpperBodyAttack
- Новый переход Empty -> LOW: Stance == 2, Gait > 1, Moving (0.1 с). Раньше у Empty не было переходов.
- Новый переход STANCE RUN -> LOW: Stance == 2 (0.1 с).
- Существующий LOW -> MID 1 (Combat == false): добавлено условие Stance != 2, чтобы вне боя поза не сбрасывалась сразу.
- Остальные переходы (MID 1, HIGH, STANCE RUN, атаки) не тронуты.

Бэкапы: artifacts/backup-2026-12-06/. Не закоммичено.
# Откат позы LOW на бегу/спринте с мечом

**Запрос:** откатить все правки позы LOW на беге/спринте с мечом.

- Player/Combat/PlayerStance.cs — восстановлен из artifacts/backup-2026-12-06/PlayerStance.cs.orig (убраны _runPose, RunPose, TickRunPose). Совпадает с бэкапом и с HEAD.
- Humanoid/HumanoidCombat.cs — восстановлен из artifacts/backup-2026-12-06/HumanoidCombat.cs.orig (убраны вызов TickRunPose и метод WantsRunPose). Совпадает с бэкапом и с HEAD.
- Player/Controller/AKER_A_K.controller — восстановлен из artifacts/backup-2026-12-06/AKER_A_K.controller.orig: убраны переходы Empty->LOW, STANCE RUN->LOW и условие Stance!=2 в LOW->MID 1. Оставлена только починка старых битых PPtr: у трёх мёртвых переходов m_DstState -8126668698654227347 / -6363566939401201294 заменён на {fileID: 0} (3 строки отличия от HEAD).

Не закоммичено.

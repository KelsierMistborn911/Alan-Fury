# Скамиус: баланс боя (напор вблизи, луч по дальним) — 2026-12-12

Файл: Assets/Alan_Fury/Player/Skamius/SkamiusBrain.cs (+198/−17). GravityBeam.cs, префаб, Акер не менялись.
Бэкап: artifacts/backup-skamius-aggro/SkamiusBrain.cs.orig; копия: artifacts/буфер/skamius-aggro/SkamiusBrain.cs.

## Принцип
- ДАЛЕКО (за зоной алебарды) — гравилуч. БЛИЗКО — алебарда и увороты (Lesovik). Луч-«толчок» вплотную не делался.

## Ближний бой (было → стало)
- attackCooldown 0.7 → 0.45; lightHold 0.28 → 0.2; comboHits 2 → 3; recoverAfterCombo 0.35 → 0.2; disengageAfterCombo 0.9 → 0.2; spacingBackoff 1.6 → 0.7; heavyChance 0.12 → 0.10; strafeFlip 1–2.2 → 0.8–1.6 с.
- Замах начинается чуть раньше: +closeAttackExtra 0.6 м к дистанции (не дальше 95% зоны).
- Удар готов — бьёт сразу, не пятится. Мёртвая зона (closeDeadzone 2.5 м) и удар не готов — короткий шаг назад прямо (BackStep), без кружения. Враг чуть дальше идеала — подступает (advanceWhenClose).
- Акер в линии удара: шаг в сторону ОТ Акера (раньше случайная сторона), боевой ходьбой (briskAllySidestep).
- После отхода из серии не кружит: spacing выключен на время контратаки.

## Увороты (код Lesovik сохранён)
- + dodgeExtraCooldown 0.5 с к паузе после уворота; dodgeSameAttackerCooldown 0.9 → 1.2.
- После уворота — контратака: counterWindow 1.2 с без отхода, серия обнуляется, удар готов через dodgeDuration + 0.05 с.
- strikeOverDefense: если в серии уже есть удар, следующий готов через ≤0.25 с, здоровье ≥45%, выносливость ≥25, враг в 90% зоны — не уворачивается/не блокирует, а добивает.

## Авто-луч (только по дальним)
- Поля: autoBeamEnabled, autoBeamWhenSlotActive (false: пока у Акера включён Q1 — луч за игроком), aiBeamCooldown 1.8, aiBeamMinRange 8 (фактически ≥ дистанция начала удара + 0.5), aiBeamMaxRange 21, aiBeamMaxCharges 2, aiBeamMinCharges 1, aiBeamInvestedMana 15, aiBeamAvoidAker, aiBeamAkerClearance 1.4.
- Условия: цель в бою, видна лучом (LOS), заряд и мана есть, GravityBeam не занят, не в увороте/замахе, Акер и напарники не в линии луча. Стреляет GravityBeam.FireNow(N, invested, dir), N = min(aiBeamMaxCharges, заряды). Луч добавляется сам (autoGravityBeam).
- Замечание: цели берутся в радиусе combatEngageRadius (14 м «Свободно», 9 м в строю), поэтому дальше этого авто-луч не стреляет; радиус не менялся.
- Команды CommandWheel и стелс не менялись (Retreat/Scout — только самозащита вблизи, луч молчит).

csc 0 ошибок (163 скрипта, runtime и UNITY_EDITOR); в Play не проверялось. Коммита нет.

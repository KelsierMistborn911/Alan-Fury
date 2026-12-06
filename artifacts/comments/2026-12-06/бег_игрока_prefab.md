# Бег игрока: Player.prefab (2026-12-06 03:35 MSK)

Запрос: 3 правки только для бега (run) игрока на Player.prefab: stepPlantFloor 0.58 → 0.85, run.speed 7 → 9, run.stepHop 0.05 → 0.12. Спринт, combatWalk и остальное не трогать. Не коммитить.

Файл: Assets/Alan_Fury/Player/Prefab/Player.prefab (компонент PlayerMovement3D, MonoBehaviour &2045750287254660310)

| Поле | Было | Стало |
|---|---|---|
| run.speed (строка 339) | 7 | 9 |
| run.stepHop (строка 345) | 0.05 | 0.12 |
| stepPlantFloor (строка 442) | 0.58 | 0.85 |

walk, sprint, combatWalk и прочие блоки не тронуты. git diff: 3 строки заменены.

Внимание: stepPlantFloor — одно общее поле компонента, не внутри блока run, поэтому влияет на все походки, а не только на бег.

Копия: artifacts/буфер/Player.prefab. Не закоммичено, в Unity не проверялось.
# Окно статуса стай (F12) — 2026-11-08

## Запрос пользователя
Сделать отдельное окно статуса стай в игре (меню разработчика): перетаскиваемое OnGUI, F12 — открыть/закрыть.
Стаи одна за другой с отступом, у каждой заголовок с фазой (Patrol / Alert / Hunt), под ней раскрывающийся список волков.
В раскрытом волке: занятость (Free / Patrol / Hunter / Retinue), боевая роль (Idle / Surround / Attack / Orbit), режим Live/Abstract,
гекс патруля (если на патруле), расстояние до игрока, жив/мёртв. Стаи искать через FindObjectsOfType<WerewolfPackManager>().
Код окна пользователь прислал сам — применён как есть.

## Изменения

### Assets/Alan_Fury/VRAGI/Fury/Pack/WerewolfPackManager.cs (+5 строк)
- После поля `private readonly List<IPackAgent> _wolves` добавлено:
  `public IReadOnlyList<IPackAgent> Wolves => _wolves;`
  Было: список волков закрыт. Стало: его можно только читать снаружи (окно). Как стая ведёт волков — не менялось.
- `Start()`: было — только `StartCoroutine(SpawnAlphaWhenReady());`.
  Стало — после этого, если на объекте менеджера нет `PackStatusWindow`, он добавляется (`AddComponent`).
  Так окно появляется само, без ручной настройки сцены. На префабы волков ничего не добавлялось.
- `Phase` уже был публичным (`public PackPhase Phase => _phase;`) — не трогали.

### Assets/Alan_Fury/VRAGI/Fury/Pack/WerewolfAttackBrain.cs (+1 строка)
- После `private WerewolfPackManager.PackRole _role` добавлено:
  `public WerewolfPackManager.PackRole CurrentRole => _role;`
  Было: роль волка нельзя прочитать снаружи. Стало: можно (только чтение).

### Assets/Alan_Fury/VRAGI/Fury/Pack/PackStatusWindow.cs (новый, 113 строк)
- `Update`: `Input.GetKeyDown(KeyCode.F12)` переключает окно (в проекте старый Input Manager).
- `OnGUI` → `GUILayout.Window` + `GUI.DragWindow` — окно можно таскать мышью.
- `DrawWindow`: все стаи через `FindObjectsOfType<WerewolfPackManager>()`, отступ между ними, заголовок «Стая N · фаза: …» (`pack.Phase`).
  Волки из `pack.Wolves`, строка-кнопка «имя · жив/мёртв», по клику раскрывается.
- `DrawWolf`: Занятость и гекс — `pack.GetOccupation(...)`; Роль — `WerewolfAttackBrain.CurrentRole`;
  Режим — `WolfDuty.live` (Live/Abstract); До игрока — `pack.player` или `PlayerRegistry.Instance.GetNearest(...)`; Статус — `IPackAgent.IsAlive`.

## Не трогали
FarSprite, круг DrawFarCircle, HUD/windup, Tracks/, Fauna/. Поведение волков не менялось. Коммит не делали.

## Копии
artifacts/буфер/: PackStatusWindow.cs, WerewolfPackManager.cs, WerewolfAttackBrain.cs
artifacts/scripts/Werewolf/: PackStatusWindow.cs

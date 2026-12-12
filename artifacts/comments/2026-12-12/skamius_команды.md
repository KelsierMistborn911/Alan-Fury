# Команды Скамиусу (колесо O) — 2026-12-12, Borislav

## Запрос
Система команд для Скамиуса: O открывает колесо (как эмоции); команды «Следуй за мной», «Жди здесь», «За мной», «Отступи», «Как дела», «Разведка»; строй — Скамиус сам выбирает сторону и держится рядом в «Следуй»/«За мной»; в строю блок по секторам с координацией (двое не берут одну атаку); «Как дела» — без ответа (жест/лог); зеркало оружия — достаёт/убирает чуть позже игрока; в стелсе команда тихая. CommandWheel → Player/, SkamiusBrain → Player/, AllyBlockCoordinator → Combat/.

## Что нашлось
- Набросков CommandWheel.cs / AllyBlockCoordinator.cs в artifacts/ нет (искал по всему artifacts/, истории git и веткам). Есть только artifacts/буфер/skamius/SkamiusBrain.cs (старая копия). Оба скрипта написаны заново.
- Колеса эмоций в проекте нет — колесо сделано на OnGUI, как остальные HUD (InvestitureHud, SpellHud).
- SkamiusBrain уже был в Assets/Alan_Fury/Player/Skamius/ и висел на Skamius.prefab — дубль не создавал, обновил на месте (GUID тот же).
- API: DrawAll/SheathAll, DrawSword/SheathSword, DrawShield/SheathShield, SetBlocking, TryParry (HumanoidCombat); SetMove(dir, gait, sneaking)/SetFace(dir) (HumanoidLocomotion) — есть, сигнатуры совпадают. Стелс — HumanoidLocomotion.IsSneaking (PlayerStealth на Player.prefab не висит).

## Файлы
- НОВЫЙ Assets/Alan_Fury/Player/CommandWheel.cs (+181) + .meta (guid e34b73e2bc15e1895ad5ac12cf8067f6). Также enum CompanionCommand { Free, Follow, Wait, Behind, Retreat, HowAreYou, Scout }.
- НОВЫЙ Assets/Alan_Fury/Combat/AllyBlockCoordinator.cs (+291) + .meta (guid 8f9f97a7702b00e2264b311596e7358a); новая папка Assets/Alan_Fury/Combat (+ Combat.meta).
- Assets/Alan_Fury/Player/Skamius/SkamiusBrain.cs (+524/−11).
- Assets/Alan_Fury/Player/Prefab/Player.prefab (+20): на корень Player добавлен компонент CommandWheel (openKey O, locomotion → PlayerMovement3D).
- Skamius.prefab не менял (SkamiusBrain уже висит, ссылки locomotion/combat целы; новые поля — с дефолтами).
- Сцены не менял: SampleScene открыта в Unity. AllyBlockCoordinator создаётся сам («AllyBlockCoordinator (auto)») при первом Skamius.

## Как работает
- CommandWheel: зажать O → колесо, мышью выбрать сектор (мёртвая зона 30 px), отпустить O → команда всем SkamiusBrain (SkamiusBrain.IssueToAll). Esc/ПКМ — отмена. Вслух: субтитр «Акер: «…!»»; Акер крадётся → «(жестом) …» только в лог, ответы Скамиуса тоже без слов. Чужие сетевые копии игрока колесо не открывают. Static CommandWheel.IsOpen.
- SkamiusBrain: Command (старт — startCommand = Free, т.е. старое поведение 5–10 м до первой команды).
  - Follow: точка сбоку 2.2 м и 0.8 м позади; сторона — ближняя, к угрозе, или проходимая (не чаще 3 с); идёт в ногу с Акером (его gait), дальше 3.5 м — бегом, дальше 16 — спринт.
  - Behind: 2.4 м позади, 0.7 м в свою сторону.
  - Wait: стоит в точке команды. Retreat: 12 м за спину Акера от угрозы, стоит там. Scout: 18 м вперёд по курсу, 4 с осмотр, доклад «Чисто»/«Впереди враги» и назад → Follow (не дольше 25 с). HowAreYou: 1.5 с смотрит на Акера + «Скамиус кивает» в лог.
  - Зеркало оружия: меч/щит повторяет за Акером через 0.25–0.55 с (не во время блока/атаки; при опасности не убирает).
  - Крадётся, когда крадётся Акер (gait ≤ 2).
  - Блок: спрашивает у AllyBlockCoordinator атаку; есть — разворот к врагу + SetBlocking(true) (щит достаёт сам), нет щита — TryParry.
- AllyBlockCoordinator: раз в 0.1 с ищет замахи (WerewolfCombat.IsWindingUp, враждебный HumanoidCombat), держит 0.55 с после замаха. Атака «в союзника» (конус ±40°) — его; атака по Акеру — тому, в чьём секторе (±100° от направления Акер→союзник) враг и кто ближе 5.5 м; одна атака — один союзник. Список врагов пересматривается раз в 1.5 с. Стороны строя тоже раздаёт (RequestSide), чтобы двое не встали с одной стороны.

## Проверка
csc из Unity 2022.3.47f1 (DotNetSdkRoslyn) по всем 159 рантайм-скриптам Assets/Alan_Fury + Library/ScriptAssemblies — 0 ошибок, с UNITY_EDITOR и без. В Play не проверялось.

Бэкап: artifacts/backup-t86-skamius-commands/ (SkamiusBrain.cs.orig, Player.prefab.orig). Копии: artifacts/буфер/skamius/.

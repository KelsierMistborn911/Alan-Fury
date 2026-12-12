# Автобой Скамиуса — 2026-12-12, Skamius I

## Запрос
Скамиус сам вступает в бой, если враги рядом и в поле зрения; выбирает цели отдельно от Акера; бьёт через HumanoidCombat / HumanoidLocomotion; не ломает CommandWheel.

## Что было в SkamiusBrain.cs до правки (Borislav, 12.12 02:36)
Следование 5–10 м, осмотр, оружие достаёт при опасности (NpcPerception ≤15 м / насторожённые ≤30 м) и повторяет за Акером, НО не атаковал и целей не имел. Команды колеса O, строй, блок через AllyBlockCoordinator (щит/парирование чужих замахов).

## CommandWheel.cs (не менял)
Колесо O на игроке → CompanionCommand { Free, Follow, Wait, Behind, Retreat, HowAreYou, Scout } → SkamiusBrain.IssueToAll. Режимов «пассив / принудительная цель» там нет — автобой привязан к существующим командам.

## Что добавлено (SkamiusBrain.cs, +600/−27)
- **Вход в бой.** Кандидаты: NpcPerception на сцене + SkeletonBrain.Alive / SkeletonArcherBrain.Alive. Живой враг — как PlayerTargeting.IsValidEnemy (WerewolfStats, GhostStats, скелеты, IDamageable); игроки из PlayerRegistry, Акер, другие напарники исключены. Призраки (attackGhosts) и манекены (attackTrainingDummies) по умолчанию выключены.
- **Поле зрения и видимость.** Новая цель берётся, если враг в радиусе (combatEngageRadius 14) И в конусе combatFovAngle (140°) ИЛИ вплотную (combatCloseAwareness 4 м, со всех сторон — бьют в спину) ИЛИ насторожён и ближе combatAlertedAwareness (8 м). Плюс прямая видимость: луч от глаз до корпуса, закрывают только Default/Terrain/Trees (losObstacleMask; персонажей и триггеры игнорирует). Текущую цель за преградой держит ещё loseSightSeconds (2.5 с).
- **Свой выбор цели (_combatTarget).** PlayerTargeting/CommandTarget Акера не читает. Оценка = дистанция − бонусы: вплотную −3, замахивается на него −3 (HumanoidCombat.IsInAttackPipeline / WerewolfCombat.IsWindingUp), стоит ≤4 м от Акера −1.5, текущая цель −2.5 (гистерезис). Пересмотр каждые 0.25 с; мёртвую/уничтоженную цель бросает в тот же кадр. Публично: CombatTarget, IsFighting, CombatTargetDistance, SetAutoCombat(bool).
- **Бой (как SkeletonBrain.TickCombat).** CommandTarget/AimDirection → HumanoidCombat; меч (и щит, если есть) достаёт сам; SetFace на цель всё время; подходит по Pathfinder (иначе напрямую), шагом/бегом/спринтом по дистанции; держит spacing = дальность оружия × spacingIdealFraction; бьёт TryHoldAttack → через lightHold/heavyHold ReleaseAttack, серия comboHits (2), пауза recoverAfterCombo; между ударами переступает боком (strafeBetweenSwings). Свой блок снимает перед замахом, блок/парирование по сигналу координатора остаётся приоритетнее движения. Нет выносливости → повтор через 0.3 с.
- **Поводок.** Free/Follow/Behind: враг не дальше combatLeashRadius (22 м) от Акера, Скамиус не дальше +4 м — иначе бросает бой и возвращается. В строю (Follow/Behind) радиус замечания меньше: formationEngageRadius 9.
- **CommandWheel.** Free/Follow/Behind — дерётся; Wait — только у точки (waitEngageRadius 5, не дальше waitLeashRadius 7 от неё, после боя возвращается); Retreat — не дерётся, пока отходит (дойдя до точки — самозащита ≤3 м, retreatSelfDefense); Scout — только самозащита ≤3 м. «Как дела» без изменений. Смена команды действует сразу.
- **Стелс.** Акер крадётся, а враг ещё не насторожён (Notice01 < порога, не IsLocked/SeesPlayer) — не нападает (кроме ≤3 м). holdFireWhenAkerSneaks.
- **Дружественный огонь.** WeaponHitbox (общий скрипт) бьёт ЛЮБОГО IDamageable в зоне удара, включая игроков из PlayerRegistry — т.е. Акера. Поэтому Скамиус не замахивается, пока Акер или другой напарник в конусе удара (coneHalfAngle+20°, дальность+1.2 м) — вместо этого переступает боком (friendlyFireGuard). Сам WeaponHitbox не менял.
- **Выход из боя.** Цель потеряна/мертва: CancelCharge, ClearTarget, меч убирается через sheathAfterSafeSeconds (8 с), если достал сам и Акер не с мечом; возвращается к следованию/команде. Зеркало оружия Акера не убирает меч в бою.
- Прочее: в драке не крадётся; гизмо — радиусы замечания и линия на цель; logCombat пишет цели в Console.

## Skamius.prefab — проверка (не менял)
HumanoidCombat: resources/loadout/hitbox/animator/weaponVisual назначены; stance/melee/movement подхватываются в Awake (PlayerStance и MeleeAction на месте); EnemyLayers = слой 9 «Fury» (там все враги: Alfa, VAUK, скелеты); слой Skamius = 6 «Player» (скелеты бьют по нему). SwordData и ShieldData существуют. Старый префаб не содержит новых полей — работают значения по умолчанию из кода.

## Проверка
csc из Unity 2022.3.47f1 по 159 рантайм-скриптам Assets/Alan_Fury (без Assembly-CSharp.dll), с UNITY_EDITOR и без — 0 ошибок. В Play не проверялось. Бэкап: artifacts/backup-skamius-combat/SkamiusBrain.cs.orig. Коммита нет.

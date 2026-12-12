using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Мозг ИИ-напарника Skamius (копия игрока, колдун ведьмовского клинка).
/// Без команды (Free) следует за Акером на дистанции 5–10 м, осматривается и готовится к бою.
///
/// АВТОБОЙ (autoCombat): сам вступает в бой с врагами, которые рядом, в поле зрения (конус combatFovAngle + круг вплотную)
/// и на прямой видимости (луч без стен/земли/деревьев). Цель выбирает САМ (_combatTarget): ближайший/самый опасный,
/// с гистерезисом; цели Акера (PlayerTargeting) не читает. Бьёт через HumanoidCombat (TryHoldAttack/ReleaseAttack),
/// двигается через HumanoidLocomotion.SetMove/SetFace (+Pathfinder). Поводок от Акера: combatLeashRadius.
/// Команды колеса O: Free/Follow/Behind — дерётся (в строю радиус меньше); Wait — только у своей точки;
/// Retreat — не дерётся, пока отходит (у точки — самозащита); Scout — только самозащита. Ввод игрока не читает.
///
/// Команды (колесо O на игроке — CommandWheel, или IssueCommand / IssueToAll из кода):
///  Следуй за мной — строй сбоку (сам выбирает сторону); За мной — строй позади;
///  Жди здесь — стоит на месте; Отступи — отходит за спину Акера от угрозы;
///  Как дела — смотрит на Акера и кивает (пока без ответа); Разведка — уходит вперёд, осматривается, возвращается.
/// В строю закрывает блоком свой сектор (AllyBlockCoordinator раздаёт атаки, чтобы двое не брали одну).
/// Атаку ПО СЕБЕ сначала пытается пропустить уворотом (вбок-назад от врага, HumanoidLocomotion.TryDodge);
/// блок/парирование — только если уворот на перезарядке, мало выносливости или уйти некуда (preferDodge).
/// В бою держит дистанцию: после серии ударов отходит из зоны удара и кружит, подходит только для удара (keepCombatDistance).
/// Оружие повторяет за Акером с небольшой задержкой. Крадётся, когда крадётся Акер; тихая команда — без слов.
///
/// Повесить на префаб Skamius рядом с HumanoidLocomotion (+ HumanoidCombat, если есть).
/// Ввод игрока НЕ читает: двигает только через HumanoidLocomotion.SetMove / SetFace.
///
/// ВАЖНО для префаба: на нём не должно быть скриптов ввода Акера (PlayerMovement3D, CombatController3D,
/// PlayerTargeting, SpellController, ...) — иначе он будет реагировать на клавиатуру Кельси.
/// Лучше голые HumanoidLocomotion + HumanoidCombat. Скрипт при старте напишет предупреждение, если найдёт такие.
///
/// Порядок исполнения -50: SetMove/SetFace вызываются в LateUpdate раньше LateUpdate мотора (0),
/// поэтому перебивают команду PlayerMovement3D, если её всё же оставили.
/// </summary>
[DefaultExecutionOrder(-50)]
public class SkamiusBrain : MonoBehaviour
{
    public enum FollowState { NoTarget, Approach, Hold, TooClose }

    [Header("Ссылки (пусто — найдёт на этом объекте)")]
    public HumanoidLocomotion locomotion;
    public HumanoidCombat combat;
    public Pathfinder pathfinder;

    [Header("Следование за Акером")]
    [Tooltip("Ближе — ходит вокруг и осматривается.")]
    public float minFollowDistance = 5f;
    [Tooltip("Дальше — подходит.")]
    public float maxFollowDistance = 10f;
    [Tooltip("До какой дистанции подходит, когда отстал (внутри 5–10, чтобы не дёргаться на границе).")]
    public float comfortDistance = 7.5f;
    [Tooltip("Запас при выходе из «слишком близко».")]
    public float closeExitMargin = 1f;
    [Tooltip("Дальше maxFollowDistance + это — бежит (gait 2), иначе идёт шагом.")]
    public float runExtraDistance = 2.5f;
    [Tooltip("Дальше этой дистанции — спринт, чтобы догнать.")]
    public float sprintDistance = 16f;

    [Header("Ходьба вокруг / перестановки")]
    public float orbitFlipMin = 3f;
    public float orbitFlipMax = 6f;
    public float idleActionMin = 2f;
    public float idleActionMax = 5f;
    [Range(0f, 1f)] public float strollChance = 0.45f;
    public float strollMinLength = 2f;
    public float strollMaxLength = 4f;
    public float strollTimeout = 4f;

    [Header("Осмотр")]
    [Tooltip("Ширина сектора осмотра при опасности/оружии (± градусов от базового направления).")]
    public float scanArc = 110f;
    public float scanIntervalMin = 0.7f;
    public float scanIntervalMax = 1.6f;
    public float glanceIntervalMin = 1.8f;
    public float glanceIntervalMax = 4.5f;
    [Range(0f, 1f)] public float glanceAtAkerChance = 0.4f;
    [Range(0f, 1f)] public float scanAtThreatChance = 0.5f;

    [Header("Опасность (NpcPerception)")]
    [Tooltip("Любой враг ближе — опасность.")]
    public float dangerRadius = 15f;
    [Tooltip("Враг, который уже что-то заметил (Notice01 > порога / IsLocked / видит игрока) — опасность до этого радиуса.")]
    public float alertedRadius = 30f;
    public float noticeThreshold = 0.15f;
    public float threatEvalInterval = 0.3f;
    [Tooltip("Как часто пересматривать список всех NpcPerception на сцене.")]
    public float threatRescanInterval = 1.5f;

    [Header("Готовность к бою (без атаки)")]
    [Tooltip("При опасности достать оружие (HumanoidCombat.DrawSword). Атаковать сам не будет.")]
    public bool drawWeaponOnDanger = true;
    [Tooltip("Убрать оружие, которое достал сам, когда опасности нет столько секунд.")]
    public bool sheathWhenSafe = true;
    public float sheathAfterSafeSeconds = 8f;

    [Header("Автобой (сам вступает в бой)")]
    [Tooltip("Сам вступает в бой с врагами рядом, которых видит. Выкл — как раньше: только следует и готовится.")]
    public bool autoCombat = true;
    [Tooltip("«Свободно»: замечает врага в пределах этого радиуса, м.")]
    public float combatEngageRadius = 14f;
    [Tooltip("«Следуй за мной» / «За мной»: замечает врага в пределах этого радиуса (в строю далеко не убегает), м.")]
    public float formationEngageRadius = 9f;
    [Tooltip("Поводок от Акера: враг дальше этого от Акера — не цель, м.")]
    public float combatLeashRadius = 22f;
    [Tooltip("Сам Скамиус дальше (поводок + запас) от Акера — бросает бой и возвращается, м.")]
    public float combatLeashSlack = 4f;
    [Tooltip("«Жди здесь»: бьёт тех, кто подошёл ближе этого, м.")]
    public float waitEngageRadius = 5f;
    [Tooltip("«Жди здесь»: от точки не отходит дальше, м.")]
    public float waitLeashRadius = 7f;
    [Tooltip("«Отступи» (дойдя до точки) / «Разведка»: только самозащита — бьёт того, кто ближе, м.")]
    public float selfDefenseRadius = 3f;
    [Tooltip("«Отступи»: дойдя до точки, всё же отбивается от тех, кто подошёл вплотную.")]
    public bool retreatSelfDefense = true;
    [Tooltip("Полный угол обзора перед собой, градусы. Вне конуса видит только вплотную и тех, кто уже насторожен.")]
    [Range(30f, 360f)] public float combatFovAngle = 140f;
    [Tooltip("Вплотную враг виден со всех сторон (бьют в спину), м.")]
    public float combatCloseAwareness = 4f;
    [Tooltip("Насторожённый враг (заметил игрока) слышен со всех сторон до этого радиуса, м.")]
    public float combatAlertedAwareness = 8f;
    [Tooltip("Что закрывает обзор (стены, земля, деревья). 0 — Default + Terrain + Trees. Персонажей луч игнорирует.")]
    public LayerMask losObstacleMask;
    [Tooltip("Глаза над центром капсулы, м.")]
    public float losEyeHeight = 0.4f;
    [Tooltip("Как часто искать/пересматривать цель, с.")]
    public float combatCheckInterval = 0.25f;
    [Tooltip("Бонус текущей цели к «выгоде» выбора (м): не прыгает между двумя врагами.")]
    public float targetStickyBonus = 2.5f;
    [Tooltip("Цель за преградой: держит её ещё столько секунд, потом бросает.")]
    public float loseSightSeconds = 2.5f;
    [Tooltip("Текущую цель бросает, когда она дальше радиуса × это.")]
    public float targetDropFactor = 1.6f;
    [Tooltip("Не бить, пока Акер крадётся, а враг ещё не насторожён (кроме самозащиты вплотную).")]
    public bool holdFireWhenAkerSneaks = true;
    [Tooltip("Бить призраков (GhostStats). По умолчанию выкл: обычный клинок может их не брать.")]
    public bool attackGhosts = false;
    [Tooltip("Бить тренировочные манекены.")]
    public bool attackTrainingDummies = false;

    [Header("Автобой: ближний бой")]
    [Tooltip("Дальность удара, м. 0 — из оружия (WeaponData.ScaledRange).")]
    public float meleeAttackRange = 0f;
    public float attackCooldown = 0.45f;
    public float lightHold = 0.2f;
    public float heavyHold = 0.75f;
    [Range(0f, 1f)] public float heavyChance = 0.1f;
    public int comboHits = 3;
    public float recoverAfterCombo = 0.2f;
    public float spacingSlack = 0.55f;
    [Tooltip("Дальше этого до цели — бежит, иначе идёт шагом.")]
    public float farChaseDistance = 9f;
    [Tooltip("Между ударами переступает боком вокруг цели.")]
    public bool strafeBetweenSwings = true;
    public float strafeFlipMin = 0.8f;
    public float strafeFlipMax = 1.6f;
    [Tooltip("Не замахиваться, пока Акер (или другой напарник) в зоне удара — оружие не различает своих.")]
    public bool friendlyFireGuard = true;
    [Tooltip("Писать в Console, кого взял в цель и когда бросил.")]
    public bool logCombat = false;

    [Header("Автобой: напор вблизи (алебарда)")]
    [Tooltip("Начинает замах чуть раньше — когда враг ещё немного дальше обычной дистанции удара, м (не дальше 95% зоны удара).")]
    public float closeAttackExtra = 0.6f;
    [Tooltip("Ближе этого враг «в мёртвой зоне» алебарды: удар готов — бьёт сразу, не отходя; нет — короткий чёткий шаг назад, м.")]
    public float closeDeadzone = 2.5f;
    [Tooltip("Если враг дальше идеальной дистанции удара больше чем на spacingSlack*0.5 — сам подступает, а не стоит.")]
    public bool advanceWhenClose = true;
    [Tooltip("Акер в линии удара: шаг в сторону быстрый (боевая ходьба), чтобы скорее вернуться к ударам.")]
    public bool briskAllySidestep = true;
    [Tooltip("После уворота столько секунд не отходит и не кружит, а сразу контратакует, с.")]
    public float counterWindow = 1.2f;
    [Tooltip("Контратака: удар становится готов через столько секунд после начала уворота (сверх его длительности), с.")]
    public float counterReadyDelay = 0.05f;
    [Tooltip("Не уворачиваться/не блокировать, когда в серии уже есть удар и следующий вот-вот готов (добивает), если здоровья хватает.")]
    public bool strikeOverDefense = true;
    [Tooltip("Следующий удар «вот-вот готов»: за столько секунд до готовности, с.")]
    public float strikeGate = 0.25f;
    [Tooltip("Добивание вместо защиты — только если здоровья не меньше этой доли (0..1).")]
    [Range(0f, 1f)] public float strikeMinHealth01 = 0.45f;
    [Tooltip("Добивание вместо защиты — только если выносливости не меньше.")]
    public float strikeMinStamina = 25f;

    [Header("Гравилуч: авто-стрельба по ДАЛЬНИМ врагам")]
    [Tooltip("Сам стреляет гравилучом по врагу, который ДАЛЕКО (за зоной удара алебарды). Вблизи луч не используется — там алебарда и увороты.")]
    public bool autoBeamEnabled = true;
    [Tooltip("Больше не используется: включённый слот «Луч» (Q1) сам по себе авто-стрельбу НЕ блокирует. Авто-луч молчит, только пока игрок сам копит/пускает луч Скамиуса (луч занят). Поле оставлено для совместимости префабов.")]
    public bool autoBeamWhenSlotActive = true;
    [Tooltip("Free / Follow / Behind: сам замечает ДАЛЬНИХ врагов для луча до aiBeamMaxRange (даже если они дальше радиуса ближнего боя и дальше поводка от Акера). Стреляет с места, от Акера не убегает.")]
    public bool aiBeamRangedScan = true;
    [Tooltip("Пауза между авто-выстрелами, с.")]
    public float aiBeamCooldown = 1.8f;
    [Tooltip("Стреляет не ближе этого, м. Фактически берётся не меньше «дистанция начала удара + 0.5 м», т.е. всегда за зоной алебарды.")]
    public float aiBeamMinRange = 8f;
    [Tooltip("Стреляет не дальше этого, м (дальность самого луча — GravityBeam.range).")]
    public float aiBeamMaxRange = 21f;
    [Tooltip("Максимум зарядов в одном авто-выстреле (больше — сильнее, но чаще пусто).")]
    public int aiBeamMaxCharges = 2;
    [Tooltip("Минимум зарядов, чтобы начать стрелять.")]
    public int aiBeamMinCharges = 1;
    [Tooltip("«Вложенная мана» выстрела (как beamSlotMana у SpellController): влияет на цену заряда и урон.")]
    public float aiBeamInvestedMana = 15f;
    [Tooltip("Не стрелять, если Акер (или другой напарник) в линии луча.")]
    public bool aiBeamAvoidAker = true;
    [Tooltip("Акер ближе этого к линии луча — линия занята, м.")]
    public float aiBeamAkerClearance = 1.4f;

    [Header("Команды (колесо O)")]
    [Tooltip("С какой команды начинать. Free — старое свободное следование 5–10 м.")]
    public CompanionCommand startCommand = CompanionCommand.Free;
    [Tooltip("Строй «Следуй за мной»: сбоку от Акера, м.")]
    public float formationSideDistance = 2.2f;
    [Tooltip("Строй «Следуй за мной»: чуть позади плеча Акера, м.")]
    public float formationBackOffset = 0.8f;
    [Tooltip("Строй «За мной»: позади Акера, м.")]
    public float behindDistance = 2.4f;
    [Tooltip("Строй «За мной»: смещение в свою сторону, м.")]
    public float behindSideOffset = 0.7f;
    [Tooltip("Ближе этого к точке строя — идёт в ногу с Акером / стоит, м.")]
    public float formationArrive = 0.7f;
    [Tooltip("Дальше этого от точки строя — бегом (и по Pathfinder), м.")]
    public float formationRunDistance = 3.5f;
    [Tooltip("Не менять сторону строя чаще, с.")]
    public float sideSwitchCooldown = 3f;
    [Tooltip("Как быстро строй поворачивается за курсом Акера (1/с).")]
    public float formationTurnSpeed = 4f;
    [Tooltip("«Жди здесь» / «Отступи»: точка достигнута на этом расстоянии, м.")]
    public float holdPointArrive = 1f;
    [Tooltip("«Отступи»: насколько отойти от угрозы за спину Акера, м.")]
    public float retreatDistance = 12f;
    [Tooltip("«Разведка»: насколько уйти вперёд по курсу Акера, м.")]
    public float scoutDistance = 18f;
    [Tooltip("«Разведка»: сколько осматриваться на месте, с.")]
    public float scoutLookTime = 4f;
    [Tooltip("«Разведка»: не дольше, потом назад, с.")]
    public float scoutMaxTime = 25f;
    [Tooltip("«Как дела»: сколько смотреть на Акера, с.")]
    public float howAreYouLookTime = 1.5f;
    [Tooltip("Крадётся, когда крадётся Акер.")]
    public bool mirrorSneak = true;

    [Header("Зеркало оружия")]
    [Tooltip("Достаёт/убирает меч и щит вслед за Акером.")]
    public bool mirrorPlayerWeapons = true;
    public float mirrorDelayMin = 0.25f;
    public float mirrorDelayMax = 0.55f;

    [Header("Блок (AllyBlockCoordinator)")]
    public bool blockEnabled = true;
    [Tooltip("Закрывать сектор Акера только в строю (Следуй / За мной). Атаки по себе блокирует всегда.")]
    public bool guardPlayerOnlyInFormation = true;
    [Tooltip("Нет щита в PlayerLoadout — парировать (TryParry) вместо блока. Если оружие умеет блок без щита (алебарда) — блокирует древком.")]
    public bool parryIfNoShield = true;

    [Header("Уклонение (уворот важнее блока)")]
    [Tooltip("Атаку по себе сначала пытается пропустить уворотом (HumanoidLocomotion.TryDodge). Блок/парирование — только если уворот недоступен.")]
    public bool preferDodge = true;
    [Tooltip("Реагирует на замах врага ближе этого, который смотрит на Скамиуса, м.")]
    public float dodgeReactRadius = 5f;
    [Tooltip("Враг «целится в меня», если Скамиус в этом полуугле перед ним, градусы.")]
    [Range(10f, 90f)] public float dodgeAimHalfAngle = 45f;
    [Tooltip("Реакция после начала замаха: случайно от min до max, с. Не прыгает в первый же кадр — уворот читаемый.")]
    public float dodgeReactionMin = 0.08f;
    public float dodgeReactionMax = 0.2f;
    [Tooltip("После уворота должно остаться столько выносливости сверх его стоимости (dodgeStaminaCost), иначе — блок.")]
    public float dodgeStaminaReserve = 10f;
    [Tooltip("Сколько метров по направлению уворота должно быть свободно (Pathfinder/MapGrid + коллайдеры), м.")]
    public float dodgeClearance = 2.6f;
    [Tooltip("Доля «назад» в увороте: 0 — чисто вбок, 1 — чисто назад от врага.")]
    [Range(0f, 1f)] public float dodgeBackBias = 0.45f;
    [Tooltip("От того же врага повторно не уворачивается раньше, с (один замах — один уворот, дальше блок).")]
    public float dodgeSameAttackerCooldown = 1.2f;
    [Tooltip("Дополнительная пауза после уворота (сверх dodgeCooldown + dodgeDuration мотора), с. Чтобы не уворачивался подряд вместо ударов.")]
    public float dodgeExtraCooldown = 0.5f;
    [Tooltip("Что мешает увороту (деревья, стены). 0 — Default + Trees.")]
    public LayerMask dodgeObstacleMask;

    [Header("Дистанция в бою")]
    [Tooltip("Держать дистанцию: после серии ударов отходит из зоны удара врага и кружит, к цели подходит только для удара.")]
    public bool keepCombatDistance = true;
    [Tooltip("Между сериями держится дальше своей дистанции удара на столько, м.")]
    public float spacingBackoff = 0.7f;
    [Tooltip("После серии ударов не лезет снова столько секунд (сверх recoverAfterCombo) — отходит и кружит, с.")]
    public float disengageAfterCombo = 0.2f;
    [Tooltip("Отход: 0 — прямо назад, 1 — в основном по кругу вокруг цели.")]
    [Range(0f, 1f)] public float retreatCircleMix = 0.5f;
    [Tooltip("Другие враги (не цель) ближе этого — отходит от них, чтобы не зажали, м.")]
    public float crowdRadius = 2.4f;
    [Tooltip("Сила отхода от толпы. 0 — выкл.")]
    [Range(0f, 2f)] public float crowdAvoidWeight = 1f;

    [Header("Оружие (алебарда)")]
    [Tooltip("Если в руке WeaponData типа Halberd и на объекте нет HalberdVisual — добавить его (процедурная модель алебарды вместо меча, щит прячется).")]
    public bool autoHalberdVisual = true;

    [Header("Гравилуч (быстрый слот «Луч» у Акера)")]
    [Tooltip("Добавить GravityBeam, если его нет. Стреляет не сам: ЛКМ Акера при включённом слоте (SkamiusBeamLink) — через SpellController.")]
    public bool autoGravityBeam = true;
    [Tooltip("Пока копит / держит луч — стоит на месте и смотрит по лучу.")]
    public bool beamStandStill = true;

    [Header("Поиск пути")]
    public bool usePathfinder = true;
    public float repathInterval = 0.75f;
    public float repathGoalMove = 2f;
    public float waypointArrive = 1.2f;

    [Header("Регистрация")]
    [Tooltip("Регистрироваться в PlayerRegistry только когда найден Акер, и после него в списке (чтобы PlayerRegistry.ResolvePrimary у врагов оставался Акером).")]
    public bool registerAfterAker = true;
    [Tooltip("Если Акера нет в PlayerRegistry — добавить его туда (как это делает NetworkPlayer), иначе враги выберут Skamius.")]
    public bool registerAkerIfMissing = true;

    [Header("Отладка")]
    public bool warnAboutPlayerScripts = true;
    public bool drawGizmos = true;

    // ---------- состояние (читать можно снаружи) ----------
    public Transform Aker { get; private set; }
    public FollowState State { get; private set; } = FollowState.NoTarget;
    public float DistanceToAker { get; private set; }
    public bool HasDanger { get; private set; }
    public Transform Threat { get; private set; }
    public float ThreatDistance { get; private set; } = float.PositiveInfinity;
    public bool IsRegistered { get; private set; }
    public CompanionCommand Command { get; private set; } = CompanionCommand.Free;
    /// <summary>Последняя команда отдана тихо (в стелсе).</summary>
    public bool QuietCommand { get; private set; }
    /// <summary>Сторона строя: -1 слева, +1 справа от Акера, 0 — не выбрана.</summary>
    public int FormationSide => _side;
    /// <summary>Враг, чью атаку сейчас держит блоком (от AllyBlockCoordinator).</summary>
    public Transform GuardTarget { get; private set; }

    static readonly List<SkamiusBrain> _all = new List<SkamiusBrain>(4);
    public static IReadOnlyList<SkamiusBrain> All => _all;

    static readonly string[] PlayerInputScriptNames =
    {
        "PlayerMovement3D", "CombatController3D", "PlayerTargeting", "RangedController",
        "SpellController", "SpellComposer", "WitchLight", "InvestitureLight",
        "InventoryUI", "LocalMapOverlay", "NetworkPlayer", "NetworkBootstrap", "CommandWheel"
    };

    // Акер
    float _nextAkerCheck;
    // угрозы
    NpcPerception[] _perceptions = new NpcPerception[0];
    float _nextRescan;
    float _nextThreatEval;
    float _lastDangerTime = -999f;
    bool _drewWeapon;
    float _nextDrawTry;
    // поведение
    float _orbitSign = 1f;
    float _nextOrbitFlip;
    float _nextIdleAction;
    bool _strolling;
    Vector3 _strollTarget;
    float _strollEnd;
    // взгляд
    Vector3 _lookDir = Vector3.forward;
    float _nextLookTime;
    // путь
    readonly List<Vector3> _path = new List<Vector3>(32);
    int _pathIndex;
    float _repathTimer;
    Vector3 _lastGoal = new Vector3(1e9f, 0f, 1e9f);
    float _nextPathfinderSearch;
    // регистрация
    bool _wantRegistered;
    float _nextRegCheck;
    // Акер: кэш компонентов и движение
    Transform _cachedAker;
    HumanoidLocomotion _akerLoco;
    HumanoidCombat _akerCombat;
    Vector3 _lastAkerPos;
    bool _akerPosValid;
    Vector3 _akerVel;
    Vector3 _akerVelDir;
    bool _akerMoving;
    Vector3 _refFwd = Vector3.forward;
    // команды
    enum ScoutPhase { Going, Looking, Returning }
    int _side;
    float _nextSideSwitch;
    Vector3 _waitPoint;
    Vector3 _retreatPoint;
    bool _pointReached;
    ScoutPhase _scoutPhase;
    Vector3 _scoutPoint;
    float _scoutStart;
    float _scoutLookEnd;
    float _howLookUntil;
    // зеркало оружия
    bool _mirrorInit;
    bool _lastAkerArmed, _lastAkerShield;
    bool _mirrorPending;
    float _mirrorAt;
    // блок
    AllyBlockCoordinator _coord;
    AllyBlockCoordinator.Ally _allyEntry;
    PlayerLoadout _loadout;
    bool _blockingByBrain;
    Transform _lastParryTarget;
    // уворот
    PlayerResources _res;
    CharacterController _cc;
    Transform _dodgeAttacker;
    float _dodgeAt;
    Transform _lastDodgedFrom;
    float _lastDodgedTime = -99f;
    Vector3 _dodgeDir;
    int _dodgeMask;
    bool _dodgeMaskInit;
    Transform _aimCacheFor;
    WerewolfCombat _aimCacheWolf;
    HumanoidCombat _aimCacheHuman;
    // автобой
    Transform _combatTarget;
    float _nextCombatCheck;
    float _lastSeenTarget;
    float _attackReadyTime;
    float _holdUntil;
    int _hitsInCombo;
    float _counterUntil;
    float _nextAiBeam;
    bool _wantHeavy;
    float _strafeSign = 1f;
    float _nextStrafeFlip;
    int _autoLosMask;
    bool _autoLosInit;
    Collider _selfCol;
    readonly List<Transform> _cands = new List<Transform>(32);
    static readonly RaycastHit[] _losHits = new RaycastHit[12];

    // ============ Жизненный цикл ============

    void Awake()
    {
        if (locomotion == null) locomotion = GetComponent<HumanoidLocomotion>();
        if (combat == null) combat = GetComponent<HumanoidCombat>();
        _loadout = GetComponent<PlayerLoadout>();
        _res = GetComponent<PlayerResources>();
        _cc = GetComponent<CharacterController>();
        Command = startCommand;
        _waitPoint = transform.position;
        _retreatPoint = transform.position;
        _refFwd = FlatDirOrForward(transform.forward);
        _lookDir = transform.forward;
        _lookDir.y = 0f;
        if (_lookDir.sqrMagnitude < 0.01f) _lookDir = Vector3.forward;
        _lookDir.Normalize();

        if (autoHalberdVisual && GetComponent<HalberdVisual>() == null)
        {
            WeaponData main = _loadout != null ? _loadout.GetMainWeapon() : null;
            if (main != null && main.type == WeaponData.WeaponType.Halberd)
                gameObject.AddComponent<HalberdVisual>();
        }

        if (autoGravityBeam) EnsureBeam();

        if (locomotion == null)
            Debug.LogWarning("SkamiusBrain: на объекте нет HumanoidLocomotion — двигаться нечем.", this);
        if (warnAboutPlayerScripts) WarnAboutPlayerScripts();
    }

    void OnEnable()
    {
        if (!_all.Contains(this)) _all.Add(this);
        _wantRegistered = true;
        _nextAkerCheck = 0f;
        ResolveAker();
        TryRegister();
        EnsureCoordinator();
    }

    void OnDisable()
    {
        _all.Remove(this);
        _wantRegistered = false;
        Unregister();
        DropTarget();
        ReleaseBlock();
        if (_coord != null) _coord.Unregister(transform);
        _coord = null;
        _allyEntry = null;
        StopMoving();
    }

    void OnDestroy()
    {
        _all.Remove(this);
        _wantRegistered = false;
        Unregister();
    }

    void EnsureCoordinator()
    {
        if (_coord != null) return;
        _coord = AllyBlockCoordinator.Instance;
        if (_coord != null) _allyEntry = _coord.Register(transform);
    }

    void LateUpdate()
    {
        if (locomotion == null) return;

        if (locomotion.IsDead)
        {
            DropTarget();
            ReleaseBlock();
            locomotion.SetMove(Vector3.zero, 1, false);
            return;
        }

        if (Aker == null || !Aker.gameObject.activeInHierarchy || Time.time >= _nextAkerCheck)
            ResolveAker();

        TickRegistration();
        TickThreats();
        TickCombatReadiness();

        // Автобой: свой выбор цели, свои атаки. Команды CommandWheel задают, где и когда он дерётся.
        bool fighting = TickAutoCombat(out Vector3 fightMove, out int fightGait, out Vector3 fightLook);

        if (Aker == null)
        {
            State = FollowState.NoTarget;
            DistanceToAker = 0f;
            Vector3 mv = fighting ? fightMove : Vector3.zero;
            Vector3 lk = fighting ? fightLook : ComputeIdleLook(Vector3.zero, false);
            ApplyBlock(fighting, ref mv, ref lk);
            ApplyBeamPose(ref mv, ref lk);
            locomotion.SetMove(mv, fighting ? fightGait : 1, false);
            locomotion.SetFace(lk);
            return;
        }

        Vector3 toAker = Aker.position - transform.position;
        toAker.y = 0f;
        DistanceToAker = toAker.magnitude;
        TickAkerMotion();
        TickWeaponMirror();

        Vector3 moveDir = Vector3.zero;
        int gait = 1;

        if (fighting)
        {
            moveDir = fightMove;
            gait = fightGait;
        }
        else
        {
            switch (Command)
            {
                case CompanionCommand.Follow: moveDir = DoFormation(false, out gait); break;
                case CompanionCommand.Behind: moveDir = DoFormation(true, out gait); break;
                case CompanionCommand.Wait: moveDir = DoHoldPoint(_waitPoint, false, out gait); break;
                case CompanionCommand.Retreat: moveDir = DoHoldPoint(_retreatPoint, true, out gait); break;
                case CompanionCommand.Scout: moveDir = DoScout(out gait); break;
                default:
                    UpdateState();
                    switch (State)
                    {
                        case FollowState.Approach: moveDir = DoApproach(out gait); break;
                        case FollowState.TooClose: moveDir = DoTooClose(out gait); break;
                        default: moveDir = DoHold(out gait); break;
                    }
                    break;
            }
        }

        bool sneak = WantsSneak && !fighting; // в драке не крадётся
        if (sneak && gait > 2) gait = 2;
        bool moving = moveDir.sqrMagnitude > 0.01f;

        Vector3 look;
        if (fighting)
            look = fightLook;
        else if (Command == CompanionCommand.Scout && _scoutPhase == ScoutPhase.Looking)
            look = ComputeScanLook(moveDir, moving);
        else
            look = ComputeLook(moveDir, moving, gait);
        if (!fighting && Time.time < _howLookUntil && !HasDanger)
        {
            Vector3 toA = FlatDir(Aker.position - transform.position);
            if (toA.sqrMagnitude > 0.01f) look = toA;
        }
        ApplyBlock(fighting, ref moveDir, ref look);
        ApplyBeamPose(ref moveDir, ref look);

        locomotion.SetMove(moveDir, gait, sneak);
        locomotion.SetFace(look);
    }

    bool WantsSneak => mirrorSneak && _akerLoco != null && _akerLoco.IsSneaking;

    // ============ Гравилуч ============

    GravityBeam _beam;

    public bool IsDeadOrDown => locomotion != null && locomotion.IsDead;
    public bool BeamSlotActive => SkamiusBeamLink.Active;

    /// <summary>GravityBeam на Скамиусе (добавляется при необходимости). Ввод — у SpellController Акера.</summary>
    public GravityBeam EnsureBeam()
    {
        if (_beam == null) _beam = GetComponent<GravityBeam>();
        if (_beam == null) _beam = gameObject.AddComponent<GravityBeam>();
        return _beam;
    }

    // SkamiusBeamLink.Set → SendMessage("OnBeamSlot", bool)
    void OnBeamSlot(bool on)
    {
        if (on) EnsureBeam();
        else if (_beam != null && _beam.IsCharging) _beam.CancelCharge();
    }

    bool BeamBusy => _beam != null && _beam.IsBusy;

    // Копит / стреляет: стоит, смотрит по лучу, блок снят.
    void ApplyBeamPose(ref Vector3 moveDir, ref Vector3 look)
    {
        if (!BeamBusy) return;
        Vector3 d = FlatDir(_beam.LastAimDirection);
        if (d.sqrMagnitude > 0.01f) look = d;
        if (beamStandStill) moveDir = Vector3.zero;
        ReleaseBlock();
    }

    // ============ Автобой ============

    /// <summary>Враг, которого Skamius бьёт сейчас (свой выбор, не цель Акера). Нет боя — null.</summary>
    public Transform CombatTarget => _combatTarget;
    public bool IsFighting => _combatTarget != null;
    public float CombatTargetDistance { get; private set; }

    /// <summary>Включить/выключить самостоятельный бой (например, из другого скрипта).</summary>
    public void SetAutoCombat(bool on)
    {
        autoCombat = on;
        if (!on) DropTarget();
    }

    // Что разрешено при текущей команде CommandWheel.
    bool GetCombatPolicy(out float engage, out Vector3 anchor, out float leash, out float slack)
    {
        engage = 0f;
        anchor = transform.position;
        leash = float.PositiveInfinity;
        slack = combatLeashSlack;
        if (!autoCombat || combat == null || locomotion == null || locomotion.IsDead) return false;

        switch (Command)
        {
            case CompanionCommand.Free:
            case CompanionCommand.Follow:
            case CompanionCommand.Behind:
                if (Aker != null)
                {
                    engage = Command == CompanionCommand.Free ? combatEngageRadius : formationEngageRadius;
                    anchor = Aker.position;
                    leash = combatLeashRadius;
                }
                else engage = selfDefenseRadius; // Акера нет — только самозащита
                return true;
            case CompanionCommand.Wait:
                engage = waitEngageRadius;
                anchor = _waitPoint;
                leash = waitLeashRadius;
                slack = 2f;
                return true;
            case CompanionCommand.Retreat:
                if (!retreatSelfDefense || !_pointReached) return false; // отходит — не дерётся
                engage = selfDefenseRadius;
                anchor = _retreatPoint;
                leash = holdPointArrive + 5f;
                slack = 2f;
                return true;
            case CompanionCommand.Scout:
                engage = selfDefenseRadius; // разведчик в драку не лезет
                return true;
        }
        return false;
    }

    // Возвращает true, если автобой сам управляет движением/взглядом в этом кадре.
    bool TickAutoCombat(out Vector3 moveDir, out int gait, out Vector3 look)
    {
        moveDir = Vector3.zero;
        gait = 1;
        look = Vector3.zero;

        _rangedBeamAllowed = RangedBeamAllowedByCommand();

        if (!GetCombatPolicy(out float engage, out Vector3 anchor, out float leash, out float slack))
        {
            DropTarget();
            _rangedBeamAllowed = false;
            return false;
        }

        // цель умерла / уничтожена — бросаем сразу, не ждём таймера
        if (_combatTarget != null && !IsHostileAlive(_combatTarget)) DropTarget();

        // слишком далеко от точки привязки (Акер / точка команды) — бросаем бой, возвращаемся
        bool tooFar = !float.IsInfinity(leash) && FlatDist(transform.position, anchor) > leash + slack;
        if (tooFar)
        {
            DropTarget();
            return false;
        }

        // Дальний враг в зоне луча (дальше ближнего боя, но ближе него никого нет): стреляет с места, строй/следование не бросает.
        if (_rangedBeamAllowed && TickRangedBeam(out moveDir, out gait, out look)) return true;

        if (Time.time >= _nextCombatCheck)
        {
            _nextCombatCheck = Time.time + combatCheckInterval;
            EvaluateTargets(engage, anchor, leash);
        }

        if (_combatTarget == null) return false;

        TickFight(_combatTarget, out moveDir, out gait, out look);
        return true;
    }

    void EvaluateTargets(float engage, Vector3 anchor, float leash)
    {
        GatherCandidates();
        Vector3 me = transform.position;
        bool akerSneaks = holdFireWhenAkerSneaks && _akerLoco != null && _akerLoco.IsSneaking;

        Transform best = null;
        float bestScore = float.PositiveInfinity;

        for (int i = 0; i < _cands.Count; i++)
        {
            Transform t = _cands[i];
            if (!IsHostileAlive(t)) continue;

            bool current = t == _combatTarget;
            float dist = FlatDist(me, t.position);
            float radius = current ? engage * targetDropFactor : engage;
            if (dist > radius) continue;
            if (!float.IsInfinity(leash) && FlatDist(t.position, anchor) > leash) continue;

            NpcPerception p = t.GetComponentInParent<NpcPerception>();
            bool alerted = p == null || p.IsLocked || p.SeesPlayer || p.Notice01 >= noticeThreshold;
            if (akerSneaks && !alerted && dist > selfDefenseRadius) continue;

            if (!current)
            {
                bool close = dist <= combatCloseAwareness;
                bool heard = alerted && dist <= combatAlertedAwareness;
                if (!close && !heard && !InFov(t)) continue;
            }

            bool los = HasLineOfSight(t);
            if (current)
            {
                if (los) _lastSeenTarget = Time.time;
                else if (Time.time - _lastSeenTarget > loseSightSeconds) continue;
            }
            else if (!los) continue;

            float score = dist - ThreatBonus(t, dist) - (current ? targetStickyBonus : 0f);
            if (score < bestScore) { bestScore = score; best = t; }
        }

        if (best == _combatTarget) return;
        if (best == null) { DropTarget(); return; }
        SwitchTarget(best);
    }

    void SwitchTarget(Transform t)
    {
        bool wasFighting = _combatTarget != null;
        _combatTarget = t;
        _lastSeenTarget = Time.time;
        _hitsInCombo = 0;
        if (!wasFighting)
        {
            ClearPath();
            _attackReadyTime = Time.time + 0.25f;
        }
        if (logCombat) Debug.Log("[SkamiusBrain] цель: " + t.name, this);
    }

    void DropTarget()
    {
        if (_combatTarget == null) return;
        if (logCombat) Debug.Log("[SkamiusBrain] бой окончен: " + _combatTarget.name, this);
        _combatTarget = null;
        _hitsInCombo = 0;
        CombatTargetDistance = 0f;
        _lastDangerTime = Time.time; // убрать меч — через sheathAfterSafeSeconds
        _nextLookTime = 0f;
        ClearPath();
        if (combat != null)
        {
            if (combat.IsCharging) combat.CancelCharge();
            combat.ClearTarget();
        }
    }

    // Кого брать первым: ближний, а тот, кто уже на нём / замахивается / бьёт Акера — раньше.
    float ThreatBonus(Transform t, float dist)
    {
        float bonus = 0f;
        if (dist <= combatCloseAwareness) bonus += 3f;

        bool attacking = false;
        HumanoidCombat hc = t.GetComponentInParent<HumanoidCombat>();
        if (hc != null && hc.IsInAttackPipeline) attacking = true;
        WerewolfCombat wc = t.GetComponentInParent<WerewolfCombat>();
        if (wc != null && wc.IsWindingUp) attacking = true;
        if (attacking && dist <= 6f)
        {
            Vector3 toMe = FlatDir(transform.position - t.position);
            if (toMe.sqrMagnitude > 0.01f && Vector3.Angle(FlatDirOrForward(t.forward), toMe) <= 45f) bonus += 3f;
        }

        if (Aker != null && FlatDist(t.position, Aker.position) <= 4f) bonus += 1.5f;
        return bonus;
    }

    void GatherCandidates()
    {
        _cands.Clear();
        for (int i = 0; i < _perceptions.Length; i++)
        {
            NpcPerception p = _perceptions[i];
            if (p == null || !p.isActiveAndEnabled) continue;
            AddCandidate(p.transform);
        }
        for (int i = 0; i < SkeletonBrain.Alive.Count; i++)
        {
            SkeletonBrain b = SkeletonBrain.Alive[i];
            if (b != null && b.isActiveAndEnabled) AddCandidate(b.transform);
        }
        for (int i = 0; i < SkeletonArcherBrain.Alive.Count; i++)
        {
            SkeletonArcherBrain b = SkeletonArcherBrain.Alive[i];
            if (b != null && b.isActiveAndEnabled) AddCandidate(b.transform);
        }
    }

    void AddCandidate(Transform t)
    {
        if (t == null || t == transform) return;
        if (!_cands.Contains(t)) _cands.Add(t);
    }

    // Живой враг, которого можно бить. Правила те же, что в PlayerTargeting.IsValidEnemy, но не зависят от целей Акера.
    bool IsHostileAlive(Transform t)
    {
        if (t == null || !t.gameObject.activeInHierarchy) return false;
        if (t == transform || t.IsChildOf(transform) || transform.IsChildOf(t)) return false;
        if (Aker != null && (t == Aker || t.IsChildOf(Aker) || Aker.IsChildOf(t))) return false;
        if (t.GetComponentInParent<SkamiusBrain>() != null) return false;
        if (IsRegisteredPlayer(t)) return false;

        WerewolfStats wolf = t.GetComponentInParent<WerewolfStats>();
        if (wolf != null) return wolf.IsAlive;
        GhostStats ghost = t.GetComponentInParent<GhostStats>();
        if (ghost != null) return attackGhosts && ghost.IsAlive;
        TrainingDummyStats dummy = t.GetComponentInParent<TrainingDummyStats>();
        if (dummy != null) return attackTrainingDummies && dummy.IsAlive;

        SkeletonArcherBrain archer = t.GetComponentInParent<SkeletonArcherBrain>();
        if (archer != null) return archer.resources == null || archer.resources.IsAlive;
        SkeletonBrain knight = t.GetComponentInParent<SkeletonBrain>();
        if (knight != null) return knight.resources == null || knight.resources.IsAlive;

        IDamageable dmg = t.GetComponentInParent<IDamageable>();
        return dmg != null && dmg.IsAlive;
    }

    static bool IsRegisteredPlayer(Transform t)
    {
        PlayerRegistry reg = PlayerRegistry.Instance;
        if (reg == null || t == null) return false;
        IReadOnlyList<Transform> list = reg.Players;
        for (int i = 0; i < list.Count; i++)
        {
            Transform p = list[i];
            if (p == null) continue;
            if (t == p || t.IsChildOf(p) || p.IsChildOf(t)) return true;
        }
        return false;
    }

    bool InFov(Transform t)
    {
        Vector3 to = FlatDir(t.position - transform.position);
        if (to.sqrMagnitude < 0.01f) return true;
        return Vector3.Angle(FlatDirOrForward(transform.forward), to) <= combatFovAngle * 0.5f;
    }

    Vector3 EyePoint()
    {
        if (_selfCol == null) _selfCol = GetComponent<Collider>();
        Vector3 c = _selfCol != null ? _selfCol.bounds.center : transform.position;
        return c + Vector3.up * losEyeHeight;
    }

    static Vector3 BodyPoint(Transform t)
    {
        Collider col = t.GetComponentInChildren<Collider>();
        if (col != null) return col.bounds.center;
        return t.position + Vector3.up * 0.9f;
    }

    // Луч глаза → корпус врага. Закрывают только стены/земля/деревья; персонажей (всё с IDamageable) и триггеры луч игнорирует.
    bool HasLineOfSight(Transform t)
    {
        if (!_autoLosInit)
        {
            _autoLosInit = true;
            _autoLosMask = LayerMask.GetMask("Default", "Terrain", "Trees");
            if (_autoLosMask == 0) _autoLosMask = Physics.DefaultRaycastLayers;
        }
        int mask = losObstacleMask.value != 0 ? losObstacleMask.value : _autoLosMask;

        Vector3 from = EyePoint();
        Vector3 to = BodyPoint(t);
        Vector3 d = to - from;
        float len = d.magnitude;
        if (len < 0.3f) return true;

        int n = Physics.RaycastNonAlloc(from, d / len, _losHits, len, mask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Collider c = _losHits[i].collider;
            if (c == null) continue;
            Transform ht = c.transform;
            if (ht == transform || ht.IsChildOf(transform)) continue;
            if (ht == t || ht.IsChildOf(t)) continue;
            if (c.GetComponentInParent<IDamageable>() != null) continue;
            return false;
        }
        return true;
    }

    float MeleeReach()
    {
        if (meleeAttackRange > 0f) return meleeAttackRange;
        WeaponData w = _loadout != null ? _loadout.GetMainWeapon() : null;
        return w != null ? w.ScaledRange : 2f * WeaponData.RangeScale;
    }

    // Оружие и щит наружу. Если меч уже был у Акера-зеркала — _drewWeapon не трогаем.
    void EnsureDrawnForFight()
    {
        if (combat == null) return;
        bool shield = HasShield;
        if (!combat.IsArmed)
        {
            if (shield) combat.DrawAll(); else combat.DrawSword();
            _drewWeapon = combat.IsArmed;
        }
        else if (shield && !combat.IsShieldArmed)
        {
            combat.DrawShield();
        }
    }

    // Один кадр боя: лицом к цели, подойти на дистанцию удара, ударить (как SkeletonBrain.TickCombat).
    void TickFight(Transform t, out Vector3 moveDir, out int gait, out Vector3 look)
    {
        moveDir = Vector3.zero;
        gait = 1;

        Vector3 to = t.position - transform.position;
        to.y = 0f;
        float dist = to.magnitude;
        Vector3 face = dist > 0.01f ? to / dist : FlatDirOrForward(transform.forward);
        look = face;
        CombatTargetDistance = dist;
        _lastDangerTime = Time.time;

        combat.CommandTarget = t;
        combat.AimDirection = face;
        if (BeamBusy) return; // луч в работе — алебардой не машет
        EnsureDrawnForFight();

        // замах/удар идёт — стоит, смотрит на цель
        if (combat.IsCharging)
        {
            if (Time.time >= _holdUntil)
            {
                combat.ReleaseAttack();
                OnSwingCommitted();
            }
            return;
        }
        if (combat.IsInAttackPipeline || combat.IsInShock) return;

        float reach = MeleeReach();
        float ideal = reach * combat.spacingIdealFraction;
        bool ready = Time.time >= _attackReadyTime;
        bool counter = Time.time < _counterUntil;
        // Дистанция: после серии (и пока удар не готов) держится на ideal + spacingBackoff — вне зоны удара врага;
        // после уворота (counter) не отходит, а контратакует; когда удар готов — бьёт, не отступая.
        bool spacing = keepCombatDistance && !ready && _hitsInCombo == 0 && !counter;
        float holdDist = spacing ? ideal + spacingBackoff : ideal;
        float baseReach = ideal + spacingSlack + 0.8f;
        float reachDist = Mathf.Max(baseReach, Mathf.Min(baseReach + closeAttackExtra, reach * 0.95f));
        bool inReach = dist <= reachDist;
        bool inHold = dist <= holdDist + spacingSlack + 0.8f;
        bool allyInLine = inReach && ready && friendlyFireGuard && AllyInSwing(face, reach);
        bool deadzone = dist < closeDeadzone;

        // Враг ДАЛЕКО (за зоной алебарды): гравилуч. Вблизи луч не стреляет — там алебарда и увороты.
        if (TryAutoBeam(t, dist, baseReach)) return;

        if (!inHold)
        {
            gait = dist >= sprintDistance ? 3 : (dist >= farChaseDistance ? 2 : 1);
            moveDir = dist > holdDist + 2.5f ? MoveToward(t.position, true) : face;
        }
        else
        {
            float error = dist - holdDist;
            if (allyInLine)
            {
                // Акер в линии удара: быстро шаг в сторону, чтобы вернуться к ударам
                moveDir = AllySidestepDir(face);
                if (moveDir.sqrMagnitude > 0.01f && briskAllySidestep) gait = 2;
            }
            else if (error < -spacingSlack)
            {
                if (ready) moveDir = Vector3.zero;                          // удар готов — бьёт отсюда, не пятится
                else if (deadzone) moveDir = BackStep(face);                // мёртвая зона: короткий чёткий шаг назад
                else if (spacing) moveDir = RetreatDir(face);
                else moveDir = strafeBetweenSwings ? StrafeDir(face) : Vector3.zero;
            }
            else if (!ready && strafeBetweenSwings) moveDir = StrafeDir(face);
            else if (advanceWhenClose && error > spacingSlack * 0.5f) moveDir = face; // подступает, а не стоит
        }

        if (keepCombatDistance && dist <= holdDist + 2.5f)
        {
            Vector3 push = CrowdPush(t);
            if (push.sqrMagnitude > 0.0004f)
            {
                Vector3 m = moveDir + push;
                moveDir = m.sqrMagnitude > 0.01f ? m.normalized : Vector3.zero;
            }
        }

        if (!inReach || !ready || allyInLine) return;

        _wantHeavy = _hitsInCombo >= comboHits - 1 && Random.value < heavyChance;
        ReleaseBlock(); // свой блок убрать перед замахом
        if (combat.TryHoldAttack())
            _holdUntil = Time.time + (_wantHeavy ? heavyHold : lightHold);
        else
            _attackReadyTime = Time.time + 0.3f; // нет выносливости / оглушён — не долбить каждый кадр
    }

    void OnSwingCommitted()
    {
        _hitsInCombo++;
        _attackReadyTime = Time.time + attackCooldown;
        if (_hitsInCombo >= comboHits)
        {
            _hitsInCombo = 0;
            _attackReadyTime = Time.time + recoverAfterCombo + (keepCombatDistance ? disengageAfterCombo : 0f);
        }
    }

    // Короткий шаг назад из мёртвой зоны (прямо назад, без кружения), если сзади проходимо.
    Vector3 BackStep(Vector3 face)
    {
        Vector3 back = -face;
        if (IsWalkable(transform.position + back * 1.2f)) return back;
        return RetreatDir(face);
    }

    // Шаг в сторону, чтобы союзник (Акер / напарник) вышел из конуса удара.
    Vector3 AllySidestepDir(Vector3 face)
    {
        Transform ally = null;
        float cone = combat != null && combat.hitbox != null ? combat.hitbox.coneHalfAngle + 20f : 80f;
        float reach = MeleeReach();
        if (Aker != null && InSwingZone(Aker, face, reach, cone)) ally = Aker;
        for (int i = 0; ally == null && i < _all.Count; i++)
        {
            SkamiusBrain b = _all[i];
            if (b != null && b != this && InSwingZone(b.transform, face, reach, cone)) ally = b.transform;
        }
        if (ally == null) return StrafeDir(face);
        Vector3 lat = Vector3.Cross(Vector3.up, face);
        Vector3 toAlly = ally.position - transform.position;
        toAlly.y = 0f;
        float sign = Vector3.Dot(lat, toAlly) > 0f ? -1f : 1f; // уходим от союзника
        Vector3 dir = lat * sign;
        if (!IsWalkable(transform.position + dir * 1.2f))
        {
            dir = -dir;
            if (!IsWalkable(transform.position + dir * 1.2f)) return StrafeDir(face);
        }
        return dir;
    }

    // ============ Гравилуч: авто-стрельба по дальним ============

    // Стреляет, только если враг за зоной удара (dist >= max(aiBeamMinRange, baseReach + 0.5)). true — выстрел начат.
    bool TryAutoBeam(Transform t, float dist, float baseReach)
    {
        if (!autoBeamEnabled || t == null || Time.time < _nextAiBeam) return false;
        // Слот Q1 сам по себе не мешает: авто-луч самостоятельный. Молчит только пока луч занят (игрок копит/стреляет) — проверка IsBusy ниже.
        float minR = Mathf.Max(aiBeamMinRange, baseReach + 0.5f);
        if (dist < minR || dist > aiBeamMaxRange) return false;
        if (locomotion == null || locomotion.IsDodging || locomotion.IsRolling) return false;
        if (combat != null && (combat.IsCharging || combat.IsInAttackPipeline || combat.IsInShock)) return false;
        if (_res != null && _res.IsDead) return false;

        if (_beam == null) _beam = GetComponent<GravityBeam>();
        if (_beam == null && autoGravityBeam) _beam = EnsureBeam();
        if (_beam == null || _beam.IsBusy) return false;

        int charges = _beam.Charges;
        if (charges < Mathf.Max(1, aiBeamMinCharges)) { _nextAiBeam = Time.time + 0.5f; LogBeamSkip("нет зарядов", t); return false; }
        int level = Mathf.Clamp(Mathf.Min(aiBeamMaxCharges, charges), 1, _beam.MaxCharges);
        float perCharge = Mathf.Max(_beam.minManaPerCharge, aiBeamInvestedMana * _beam.manaPerChargeFraction);
        while (level > 1 && _res != null && !_res.HasMana(perCharge * level)) level--;
        if (_res != null && !_res.HasMana(perCharge * level)) { _nextAiBeam = Time.time + 0.5f; LogBeamSkip("мало маны", t); return false; }

        if (!HasLineOfSight(t)) { _nextAiBeam = Time.time + 0.4f; LogBeamSkip("нет прямой видимости", t); return false; }
        Vector3 origin = _beam.Origin();
        Vector3 dir = BodyPoint(t) - origin;
        if (dir.sqrMagnitude < 0.01f) return false;
        dir.Normalize();
        if (aiBeamAvoidAker && AllyInBeamLine(origin, dir, dist + 1f)) { _nextAiBeam = Time.time + 0.4f; LogBeamSkip("союзник на линии луча", t); return false; }

        ReleaseBlock();
        if (!_beam.FireNow(level, aiBeamInvestedMana, dir)) { _nextAiBeam = Time.time + 0.5f; LogBeamSkip("GravityBeam отказал", t); return false; }
        _nextAiBeam = Time.time + aiBeamCooldown;
        if (logCombat) Debug.Log("[SkamiusBrain] авто-луч x" + level + " по " + t.name + " (" + dist.ToString("0.0") + " м)", this);
        return true;
    }

    // ============ Гравилуч: самостоятельный поиск ДАЛЬНИХ целей ============

    bool _rangedBeamAllowed;
    Transform _rangedBeamTarget;
    float _nextBeamSkipLog;

    // Дальний луч сам по себе — только в Free / Follow / Behind (при Aker). Wait / Retreat / Scout — как раньше.
    bool RangedBeamAllowedByCommand()
    {
        if (!aiBeamRangedScan || !autoBeamEnabled || !autoCombat || Aker == null) return false;
        if (combat == null || locomotion == null || locomotion.IsDead) return false;
        return Command == CompanionCommand.Free || Command == CompanionCommand.Follow || Command == CompanionCommand.Behind;
    }

    float BeamMinRange()
    {
        float reach = MeleeReach();
        float ideal = combat != null ? reach * combat.spacingIdealFraction : reach * 0.7f;
        float baseReach = ideal + spacingSlack + 0.8f;
        return Mathf.Max(aiBeamMinRange, baseReach + 0.5f);
    }

    float BeamMaxRange()
    {
        float max = aiBeamMaxRange;
        if (_beam != null && _beam.range > 1f) max = Mathf.Min(max, _beam.range - 0.5f);
        return max;
    }

    // Есть ли рядом (ближе минимальной дистанции луча) живой видимый враг — тогда ближний бой, не луч.
    bool AnyCloseHostile(float minR)
    {
        GatherCandidates();
        for (int i = 0; i < _cands.Count; i++)
        {
            Transform t = _cands[i];
            if (!IsHostileAlive(t)) continue;
            if (FlatDist(transform.position, t.position) < minR && HasLineOfSight(t)) return true;
        }
        return false;
    }

    // Дальний враг для луча: в кольце [minR, maxR], в поле зрения (или рядом/настороже), на прямой видимости, без поводка от Акера.
    Transform FindRangedBeamTarget(float minR, float maxR)
    {
        GatherCandidates();
        Vector3 me = transform.position;
        bool akerSneaks = holdFireWhenAkerSneaks && _akerLoco != null && _akerLoco.IsSneaking;
        Transform best = null;
        float bestScore = float.PositiveInfinity;
        for (int i = 0; i < _cands.Count; i++)
        {
            Transform t = _cands[i];
            if (!IsHostileAlive(t)) continue;
            float dist = FlatDist(me, t.position);
            if (dist < minR || dist > maxR) continue;

            NpcPerception p = t.GetComponentInParent<NpcPerception>();
            bool alerted = p == null || p.IsLocked || p.SeesPlayer || p.Notice01 >= noticeThreshold;
            if (akerSneaks && !alerted) continue;
            bool heard = alerted && dist <= combatAlertedAwareness;
            if (!heard && t != _rangedBeamTarget && !InFov(t)) continue;
            if (!HasLineOfSight(t)) continue;

            float score = dist - (t == _rangedBeamTarget ? targetStickyBonus : 0f);
            if (score < bestScore) { bestScore = score; best = t; }
        }
        return best;
    }

    // true — автобой управляет кадром (луч летит/начат по дальнему врагу).
    bool TickRangedBeam(out Vector3 moveDir, out int gait, out Vector3 look)
    {
        moveDir = Vector3.zero;
        gait = 1;
        look = Vector3.zero;

        // ближний бой с текущей целью важнее луча
        float minR = BeamMinRange();
        if (_combatTarget != null && FlatDist(transform.position, _combatTarget.position) < minR) { _rangedBeamTarget = null; return false; }

        if (_beam == null && autoGravityBeam) _beam = EnsureBeam();

        // луч уже летит по дальней цели — стоим и смотрим по лучу (позу задаёт ApplyBeamPose)
        if (BeamBusy && _rangedBeamTarget != null && _combatTarget == null)
        {
            look = FlatDir(_rangedBeamTarget.position - transform.position);
            return true;
        }

        if (AnyCloseHostile(minR)) { _rangedBeamTarget = null; return false; }

        Transform t = null;
        if (_combatTarget != null)
        {
            float d = FlatDist(transform.position, _combatTarget.position);
            if (d >= minR && d <= BeamMaxRange()) t = _combatTarget;
        }
        if (t == null) t = FindRangedBeamTarget(minR, BeamMaxRange());
        _rangedBeamTarget = t;
        if (t == null) return false;

        float dist = FlatDist(transform.position, t.position);
        float reach = MeleeReach();
        float ideal = combat != null ? reach * combat.spacingIdealFraction : reach * 0.7f;
        float baseReach = ideal + spacingSlack + 0.8f;
        bool fired = TryAutoBeam(t, dist, baseReach);
        if (!fired && !BeamBusy) return false;

        look = FlatDir(t.position - transform.position);
        _lastDangerTime = Time.time;
        return true;
    }

    void LogBeamSkip(string why, Transform t)
    {
        if (!logCombat || Time.time < _nextBeamSkipLog) return;
        _nextBeamSkipLog = Time.time + 2f;
        Debug.Log("[SkamiusBrain] авто-луч пропущен: " + why + (t != null ? " (" + t.name + ")" : ""), this);
    }

    bool AllyInBeamLine(Vector3 origin, Vector3 dir, float length)
    {
        if (Aker != null && PointNearSegment(Aker.position + Vector3.up, origin, dir, length, aiBeamAkerClearance)) return true;
        for (int i = 0; i < _all.Count; i++)
        {
            SkamiusBrain b = _all[i];
            if (b == null || b == this) continue;
            if (PointNearSegment(b.transform.position + Vector3.up, origin, dir, length, aiBeamAkerClearance)) return true;
        }
        return false;
    }

    static bool PointNearSegment(Vector3 p, Vector3 origin, Vector3 dir, float length, float radius)
    {
        float along = Vector3.Dot(p - origin, dir);
        if (along < 0f || along > length) return false;
        return (p - (origin + dir * along)).sqrMagnitude < radius * radius;
    }

    // Укол контратаки после уворота: не отходит, удар почти сразу готов.
    void OnDodgedCounter()
    {
        _counterUntil = Time.time + counterWindow;
        _hitsInCombo = 0;
        float dd = locomotion != null ? locomotion.dodgeDuration : 0.4f;
        _attackReadyTime = Mathf.Min(_attackReadyTime, Time.time + dd + counterReadyDelay);
    }

    // Серия идёт, следующий удар вот-вот готов, здоровья хватает — добиваем вместо уворота/блока.
    bool PreferStrikeOverDefense()
    {
        if (!strikeOverDefense || _combatTarget == null || combat == null || locomotion == null) return false;
        if (locomotion.IsDodging || locomotion.IsRolling) return false;
        if (_hitsInCombo <= 0 || Time.time < _attackReadyTime - strikeGate) return false;
        if (_res != null && (_res.HealthPercent < strikeMinHealth01 || _res.CurrentStamina < strikeMinStamina)) return false;
        float d = FlatDist(transform.position, _combatTarget.position);
        return d <= MeleeReach() * 0.9f;
    }

    // Переступание боком вокруг цели между ударами.
    Vector3 StrafeDir(Vector3 face)
    {
        if (Time.time >= _nextStrafeFlip)
        {
            _strafeSign = -_strafeSign;
            _nextStrafeFlip = Time.time + Random.Range(strafeFlipMin, strafeFlipMax);
        }
        Vector3 dir = Vector3.Cross(Vector3.up, face) * _strafeSign;
        if (!IsWalkable(transform.position + dir * 1.2f))
        {
            _strafeSign = -_strafeSign;
            dir = -dir;
            if (!IsWalkable(transform.position + dir * 1.2f)) return Vector3.zero;
        }
        return dir;
    }

    // WeaponHitbox бьёт любого IDamageable в зоне, включая Акера (PlayerRegistry) — не замахиваемся, пока он в конусе.
    bool AllyInSwing(Vector3 face, float reach)
    {
        float cone = combat != null && combat.hitbox != null ? combat.hitbox.coneHalfAngle + 20f : 80f;
        if (Aker != null && InSwingZone(Aker, face, reach, cone)) return true;
        for (int i = 0; i < _all.Count; i++)
        {
            SkamiusBrain b = _all[i];
            if (b == null || b == this) continue;
            if (InSwingZone(b.transform, face, reach, cone)) return true;
        }
        return false;
    }

    bool InSwingZone(Transform a, Vector3 face, float reach, float coneHalf)
    {
        Vector3 to = a.position - transform.position;
        to.y = 0f;
        float d = to.magnitude;
        if (d > reach + 1.2f) return false;
        if (d < 0.4f) return true;
        return Vector3.Angle(face, to) <= coneHalf;
    }

    // Отход между сериями: назад + по кругу (retreatCircleMix), не в непроходимое.
    Vector3 RetreatDir(Vector3 face)
    {
        Vector3 back = -face;
        Vector3 side = strafeBetweenSwings ? StrafeDir(face) : Vector3.zero;
        Vector3 d = back * (1f - retreatCircleMix) + side * retreatCircleMix;
        d = d.sqrMagnitude > 0.01f ? d.normalized : back;
        Vector3 p = transform.position;
        if (IsWalkable(p + d * 1.5f)) return d;
        if (side.sqrMagnitude > 0.01f && IsWalkable(p + side * 1.5f)) return side;
        if (IsWalkable(p + back * 1.5f)) return back;
        return Vector3.zero;
    }

    // Отталкивание от других врагов рядом (не от цели), чтобы не зажали со всех сторон.
    Vector3 CrowdPush(Transform target)
    {
        if (crowdAvoidWeight <= 0f || crowdRadius <= 0.1f) return Vector3.zero;
        Vector3 me = transform.position;
        Vector3 push = Vector3.zero;
        for (int i = 0; i < _cands.Count; i++)
        {
            Transform t = _cands[i];
            if (t == null || t == target) continue;
            Vector3 d = me - t.position;
            d.y = 0f;
            float m = d.magnitude;
            if (m >= crowdRadius || m < 0.01f) continue;
            if (!IsHostileAlive(t)) continue;
            push += d / m * (1f - m / crowdRadius);
        }
        return push * crowdAvoidWeight;
    }

    // ============ Уворот (важнее блока) ============

    /// <summary>Скамиус сейчас в увороте или вот-вот увернётся (реакция на замах).</summary>
    public bool IsEvading => locomotion != null && (locomotion.IsDodging || (_dodgeAttacker != null && Time.time < _dodgeAt));

    // true — уворачивается (или реагирует, вот-вот уйдёт): блок не нужен. false — уворот невозможен, работает блок.
    bool TickDodge(ref Vector3 moveDir, ref Vector3 look)
    {
        if (!preferDodge || locomotion == null || BeamBusy) { _dodgeAttacker = null; return false; }

        // уже летит в увороте: держим направление (иначе мотор довернёт к SetMove), смотрим на врага
        if (locomotion.IsDodging || locomotion.IsRolling)
        {
            if (_dodgeDir.sqrMagnitude > 0.01f) moveDir = _dodgeDir;
            if (_lastDodgedFrom != null)
            {
                Vector3 f = FlatDir(_lastDodgedFrom.position - transform.position);
                if (f.sqrMagnitude > 0.01f) look = f;
            }
            return true;
        }

        Transform atk = IncomingAttacker(out Vector3 from);
        if (atk == null) { _dodgeAttacker = null; return false; }
        if (atk == _lastDodgedFrom && Time.time - _lastDodgedTime < dodgeSameAttackerCooldown)
        { _dodgeAttacker = null; return false; }
        if (!CanDodgeNow() || !PickDodgeDir(atk, from, out Vector3 dir)) { _dodgeAttacker = null; return false; }

        Vector3 face = FlatDir(from - transform.position);
        if (face.sqrMagnitude > 0.01f) look = face;
        if (atk != _dodgeAttacker)
        {
            _dodgeAttacker = atk;
            _dodgeAt = Time.time + Random.Range(dodgeReactionMin, Mathf.Max(dodgeReactionMin, dodgeReactionMax));
        }
        moveDir = dir; // уже смещается в сторону уворота — читаемо
        if (Time.time < _dodgeAt) return true;

        if (combat != null && combat.IsBlocking) ReleaseBlock();
        if (locomotion.TryDodge(dir))
        {
            _dodgeDir = dir;
            _lastDodgedFrom = atk;
            _lastDodgedTime = Time.time;
            _dodgeAttacker = null;
            OnDodgedCounter();
            if (logCombat) Debug.Log("[SkamiusBrain] уворот от " + atk.name, this);
            return true;
        }
        _dodgeAttacker = null;
        return false; // не вышло (выносливость, кулдаун мотора) — блок
    }

    // Чья атака летит в меня: раздача AllyBlockCoordinator (только если враг смотрит на меня), иначе замах цели боя.
    Transform IncomingAttacker(out Vector3 from)
    {
        from = Vector3.zero;
        if (_coord == null) EnsureCoordinator();
        if (_coord != null)
        {
            Transform a = _coord.GetAssignment(transform, out Vector3 af);
            if (a != null && AimsAtMe(a))
            {
                from = a.position;
                return a;
            }
        }
        Transform t = _combatTarget;
        if (t != null && AimsAtMe(t) && IsWindingUp(t))
        {
            from = t.position;
            return t;
        }
        return null;
    }

    bool AimsAtMe(Transform a)
    {
        Vector3 toMe = transform.position - a.position;
        toMe.y = 0f;
        float d = toMe.magnitude;
        if (d > dodgeReactRadius) return false;
        if (d < 0.3f) return true;
        return Vector3.Angle(FlatDirOrForward(a.forward), toMe / d) <= dodgeAimHalfAngle;
    }

    bool IsWindingUp(Transform t)
    {
        if (t != _aimCacheFor)
        {
            _aimCacheFor = t;
            _aimCacheWolf = t.GetComponentInParent<WerewolfCombat>();
            _aimCacheHuman = t.GetComponentInParent<HumanoidCombat>();
        }
        if (_aimCacheWolf != null && _aimCacheWolf.isActiveAndEnabled && _aimCacheWolf.IsWindingUp) return true;
        if (_aimCacheHuman != null && _aimCacheHuman.isActiveAndEnabled
            && (_aimCacheHuman.IsWindingUp || _aimCacheHuman.IsAttacking)) return true;
        return false;
    }

    bool CanDodgeNow()
    {
        if (locomotion.IsDead || locomotion.IsDodging || locomotion.IsRolling) return false;
        if (Time.time - _lastDodgedTime < locomotion.dodgeCooldown + locomotion.dodgeDuration + dodgeExtraCooldown) return false;
        if (combat != null && (combat.IsCharging || combat.IsInShock)) return false;
        if (_res != null && _res.CurrentStamina < locomotion.dodgeStaminaCost + dodgeStaminaReserve) return false;
        return true;
    }

    // Направление: вбок от линии удара (в ту сторону, где уже стоим) с долей «назад»; затем другая сторона,
    // чисто вбок, чисто назад. Первое свободное (проходимо + без коллайдера + не в другого врага).
    bool PickDodgeDir(Transform atk, Vector3 from, out Vector3 dir)
    {
        Vector3 away = FlatDir(transform.position - from);
        if (away.sqrMagnitude < 0.01f) away = -FlatDirOrForward(transform.forward);
        Vector3 side = Vector3.Cross(Vector3.up, away);
        // справа от линии взгляда врага — уходим ещё правее, слева — левее (из линии удара)
        Vector3 atkRight = Vector3.Cross(Vector3.up, FlatDirOrForward(atk.forward));
        Vector3 preferLat = Vector3.Dot(atkRight, transform.position - from) >= 0f ? atkRight : -atkRight;
        Vector3 s1 = Vector3.Dot(side, preferLat) >= 0f ? side : -side;
        float back = dodgeBackBias;
        float lat = 1f - dodgeBackBias * 0.5f;

        Vector3 c0 = (s1 * lat + away * back).normalized;
        Vector3 c1 = (-s1 * lat + away * back).normalized;
        if (DodgeLaneClear(c0)) { dir = c0; return true; }
        if (DodgeLaneClear(c1)) { dir = c1; return true; }
        if (DodgeLaneClear(s1)) { dir = s1; return true; }
        if (DodgeLaneClear(-s1)) { dir = -s1; return true; }
        if (DodgeLaneClear(away)) { dir = away; return true; }
        dir = Vector3.zero;
        return false;
    }

    bool DodgeLaneClear(Vector3 dir)
    {
        Vector3 p = transform.position;
        Vector3 end = p + dir * dodgeClearance;
        if (!IsWalkable(p + dir * (dodgeClearance * 0.5f)) || !IsWalkable(end)) return false;

        if (!_dodgeMaskInit)
        {
            _dodgeMaskInit = true;
            _dodgeMask = dodgeObstacleMask.value != 0 ? dodgeObstacleMask.value : LayerMask.GetMask("Default", "Trees");
        }
        float r = 0.35f;
        Vector3 chest = p + Vector3.up * 0.3f;
        if (_cc != null)
        {
            r = Mathf.Max(0.2f, _cc.radius * 0.8f);
            chest = transform.TransformPoint(_cc.center) + Vector3.up * 0.3f;
        }
        if (_dodgeMask != 0 && Physics.SphereCast(chest, r, dir, out RaycastHit hit, dodgeClearance, _dodgeMask,
                                                  QueryTriggerInteraction.Ignore))
        {
            Collider c = hit.collider;
            if (c != null && !(c is CharacterController) && !(c is TerrainCollider) && !c.transform.IsChildOf(transform))
                return false;
        }

        // не прыгать в другого врага
        for (int i = 0; i < _cands.Count; i++)
        {
            Transform t = _cands[i];
            if (t == null) continue;
            Vector3 d = t.position - end;
            d.y = 0f;
            if (d.sqrMagnitude < 1.5f * 1.5f && IsHostileAlive(t)) return false;
        }
        return true;
    }

    // Блок: во время своего замаха не мешаем; в бою стоим, пока держим блок.
    // Сначала уворот (TickDodge): атаку по себе — уйти; блок/парирование — только если увернуться нельзя.
    void ApplyBlock(bool fighting, ref Vector3 moveDir, ref Vector3 look)
    {
        bool swinging = fighting && combat != null && combat.IsInAttackPipeline;
        if (swinging) { ReleaseBlock(); return; }
        if (fighting && PreferStrikeOverDefense()) { ReleaseBlock(); _dodgeAttacker = null; return; }
        if (TickDodge(ref moveDir, ref look)) { ReleaseBlock(); return; }
        if (TickBlock(out Vector3 blockLook))
        {
            look = blockLook;
            if (fighting) moveDir = Vector3.zero;
        }
    }

    // ============ Команды ============

    /// <summary>Отдать команду всем активным напарникам. Возвращает, сколько получили.</summary>
    public static int IssueToAll(CompanionCommand cmd, bool quiet, Transform issuer)
    {
        int n = 0;
        for (int i = _all.Count - 1; i >= 0; i--)
        {
            SkamiusBrain b = _all[i];
            if (b == null) { _all.RemoveAt(i); continue; }
            if (!b.isActiveAndEnabled) continue;
            if (b.locomotion != null && b.locomotion.IsDead) continue;
            b.IssueCommand(cmd, quiet, issuer);
            n++;
        }
        return n;
    }

    /// <summary>Команда напарнику. quiet — тихо (в стелсе): ответы без слов.</summary>
    public void IssueCommand(CompanionCommand cmd, bool quiet, Transform issuer = null)
    {
        QuietCommand = quiet;
        if (issuer != null && issuer != transform && issuer.GetComponentInParent<SkamiusBrain>() == null
            && issuer != Aker)
        {
            Aker = issuer;
            _nextAkerCheck = Time.time + 2f;
            CacheAker();
        }

        if (cmd == CompanionCommand.HowAreYou)
        {
            _howLookUntil = Time.time + howAreYouLookTime;
            // TODO: вопросы/ответы с облачком — позже. Пока только жест.
            GameMessages.Log(quiet ? "Скамиус молча кивает." : "Скамиус кивает: держится.");
            return;
        }

        Command = cmd;
        _strolling = false;
        _pointReached = false;
        ClearPath();

        switch (cmd)
        {
            case CompanionCommand.Wait:
                _waitPoint = transform.position;
                break;
            case CompanionCommand.Retreat:
                _retreatPoint = ComputeRetreatPoint();
                break;
            case CompanionCommand.Scout:
                _scoutPhase = ScoutPhase.Going;
                _scoutStart = Time.time;
                _scoutPoint = ComputeScoutPoint();
                break;
            case CompanionCommand.Free:
                EnterState(FollowState.NoTarget);
                break;
        }

        if (cmd != CompanionCommand.Follow && cmd != CompanionCommand.Behind)
        {
            _side = 0;
            if (_coord != null) _coord.ReleaseSide(transform);
        }
    }

    void Say(string loud, string quiet)
    {
        if (QuietCommand) GameMessages.Log(quiet);
        else GameMessages.Subtitle(loud);
    }

    // Строй: «Следуй за мной» — сбоку, «За мной» — позади. Идёт в ногу с Акером.
    Vector3 DoFormation(bool behind, out int gait)
    {
        Vector3 fwd = _refFwd;
        Vector3 right = Vector3.Cross(Vector3.up, fwd);
        TickSide(right);

        Vector3 goal = behind
            ? Aker.position - fwd * behindDistance + right * (_side * behindSideOffset)
            : Aker.position + right * (_side * formationSideDistance) - fwd * formationBackOffset;

        Vector3 to = goal - transform.position;
        to.y = 0f;
        float d = to.magnitude;
        int akerGait = _akerLoco != null ? Mathf.Clamp(_akerLoco.CurrentGaitLevel, 1, 3) : 1;

        if (d <= formationArrive)
        {
            gait = _akerMoving ? akerGait : 1;
            return _akerMoving ? _akerVelDir : Vector3.zero;
        }

        if (d >= sprintDistance) gait = 3;
        else if (d >= formationRunDistance) gait = Mathf.Max(2, akerGait);
        else gait = _akerMoving ? akerGait : 1;

        if (d < formationRunDistance && _akerMoving)
        {
            // рядом: курс Акера + подтяжка к своей точке
            float pull = Mathf.Clamp01(d / formationRunDistance) * 1.5f;
            Vector3 dir = _akerVelDir + (to / d) * pull;
            return FlatDir(dir);
        }
        return MoveToward(goal, d >= formationRunDistance);
    }

    // Сторона строя: сам выбирает ближнюю, к угрозе, или проходимую.
    void TickSide(Vector3 right)
    {
        if (_side == 0)
        {
            int s0 = Vector3.Dot(transform.position - Aker.position, right) >= 0f ? 1 : -1;
            _side = _coord != null ? _coord.RequestSide(transform, s0) : s0;
            _nextSideSwitch = Time.time + sideSwitchCooldown;
            return;
        }
        if (Time.time < _nextSideSwitch) return;

        int want = _side;
        if (HasDanger && Threat != null)
        {
            float s = Vector3.Dot(Threat.position - Aker.position, right);
            if (Mathf.Abs(s) > 1.5f) want = s > 0f ? 1 : -1; // встать между угрозой и Акером
        }
        Vector3 p = Aker.position + right * (want * formationSideDistance);
        Vector3 q = Aker.position - right * (want * formationSideDistance);
        if (!IsWalkable(p) && IsWalkable(q)) want = -want;

        if (want != _side)
        {
            _side = _coord != null ? _coord.RequestSide(transform, want) : want;
            _nextSideSwitch = Time.time + sideSwitchCooldown;
        }
        else _nextSideSwitch = Time.time + 0.5f;
    }

    // «Жди здесь» / «Отступи»: дойти до точки и стоять, осматриваясь.
    Vector3 DoHoldPoint(Vector3 point, bool run, out int gait)
    {
        gait = 1;
        Vector3 to = point - transform.position;
        to.y = 0f;
        float d = to.magnitude;
        float leave = holdPointArrive + 0.8f;
        if (_pointReached && d <= leave) return Vector3.zero;
        if (d <= holdPointArrive) { _pointReached = true; ClearPath(); return Vector3.zero; }
        _pointReached = false;
        gait = d >= sprintDistance ? 3 : ((run || d >= formationRunDistance * 2f) ? 2 : 1);
        return MoveToward(point, true);
    }

    // «Разведка»: вперёд по курсу Акера → осмотр → назад, доклад.
    Vector3 DoScout(out int gait)
    {
        gait = 2;
        float t = Time.time;
        if (_scoutPhase != ScoutPhase.Returning)
        {
            if (HasDanger)
            {
                Say("Скамиус: «Впереди враги!»", "Скамиус жестом: впереди враги.");
                _scoutPhase = ScoutPhase.Returning;
                ClearPath();
            }
            else if (t - _scoutStart > scoutMaxTime)
            {
                _scoutPhase = ScoutPhase.Returning;
                ClearPath();
            }
        }

        switch (_scoutPhase)
        {
            case ScoutPhase.Going:
            {
                Vector3 to = _scoutPoint - transform.position;
                to.y = 0f;
                if (to.magnitude <= 1.5f)
                {
                    _scoutPhase = ScoutPhase.Looking;
                    _scoutLookEnd = t + scoutLookTime;
                    _nextLookTime = 0f;
                    return Vector3.zero;
                }
                return MoveToward(_scoutPoint, true);
            }
            case ScoutPhase.Looking:
                if (t >= _scoutLookEnd)
                {
                    Say("Скамиус: «Чисто.»", "Скамиус жестом: чисто.");
                    _scoutPhase = ScoutPhase.Returning;
                    ClearPath();
                }
                return Vector3.zero;
            default:
                if (DistanceToAker <= comfortDistance)
                {
                    IssueCommand(CompanionCommand.Follow, QuietCommand);
                    return Vector3.zero;
                }
                gait = DistanceToAker >= sprintDistance ? 3 : 2;
                return MoveToward(Aker.position, true);
        }
    }

    Vector3 ComputeRetreatPoint()
    {
        Vector3 basePos = Aker != null ? Aker.position : transform.position;
        Vector3 away = Vector3.zero;
        if (Threat != null) away = FlatDir(basePos - Threat.position);
        if (away.sqrMagnitude < 0.01f && Aker != null) away = -FlatDirOrForward(Aker.forward);
        if (away.sqrMagnitude < 0.01f) away = -FlatDirOrForward(transform.forward);
        return SnapWalkable(basePos + away * retreatDistance);
    }

    Vector3 ComputeScoutPoint()
    {
        Vector3 basePos = Aker != null ? Aker.position : transform.position;
        Vector3 fwd = Aker != null ? FlatDirOrForward(_akerMoving ? _akerVelDir : Aker.forward) : FlatDirOrForward(transform.forward);
        return SnapWalkable(basePos + fwd * scoutDistance);
    }

    Vector3 SnapWalkable(Vector3 p)
    {
        Pathfinder pf = usePathfinder ? GetPathfinder() : null;
        if (pf != null && pf.IsReady && pf.ContainsWorld(p))
        {
            Vector3 w = pf.NearestWalkableWorld(p, out bool found);
            if (found) return w;
        }
        return p;
    }

    // ============ Акер: движение ============

    void TickAkerMotion()
    {
        float dt = Time.deltaTime;
        Vector3 p = Aker.position;
        if (_akerPosValid && dt > 0.0001f)
        {
            Vector3 v = (p - _lastAkerPos) / dt;
            v.y = 0f;
            if (v.sqrMagnitude > 400f) v = Vector3.zero; // телепорт / рывок — не курс
            _akerVel = Vector3.Lerp(_akerVel, v, 1f - Mathf.Exp(-10f * dt));
        }
        _lastAkerPos = p;
        _akerPosValid = true;

        _akerMoving = _akerVel.sqrMagnitude > 0.25f;
        _akerVelDir = _akerMoving ? _akerVel.normalized : Vector3.zero;

        Vector3 want = _akerMoving ? _akerVelDir : FlatDirOrForward(Aker.forward);
        _refFwd = FlatDirOrForward(Vector3.Slerp(_refFwd, want, 1f - Mathf.Exp(-formationTurnSpeed * dt)));
    }

    void CacheAker()
    {
        if (_cachedAker == Aker) return;
        _cachedAker = Aker;
        _akerLoco = Aker != null ? Aker.GetComponent<HumanoidLocomotion>() : null;
        _akerCombat = Aker != null ? Aker.GetComponent<HumanoidCombat>() : null;
        _akerPosValid = false;
        _akerVel = Vector3.zero;
        _mirrorInit = false;
    }

    // ============ Зеркало оружия ============

    void TickWeaponMirror()
    {
        if (combat != null && !HasShield && combat.IsShieldArmed && !combat.IsBlocking)
            combat.SheathShield(); // щита нет (алебарда) — «пустой» щит не держим
        if (!mirrorPlayerWeapons || combat == null || _akerCombat == null) return;
        bool aArmed = _akerCombat.IsArmed;
        bool aShield = _akerCombat.IsShieldArmed;

        if (!_mirrorInit)
        {
            _mirrorInit = true;
            _lastAkerArmed = aArmed;
            _lastAkerShield = aShield;
            _mirrorPending = aArmed != combat.IsArmed || aShield != combat.IsShieldArmed;
            _mirrorAt = Time.time + Random.Range(mirrorDelayMin, mirrorDelayMax);
        }
        else if (aArmed != _lastAkerArmed || aShield != _lastAkerShield)
        {
            _lastAkerArmed = aArmed;
            _lastAkerShield = aShield;
            _mirrorPending = true;
            _mirrorAt = Time.time + Random.Range(mirrorDelayMin, mirrorDelayMax);
        }

        if (!_mirrorPending || Time.time < _mirrorAt) return;
        if (combat.IsInAttackPipeline || combat.IsBlocking) { _mirrorAt = Time.time + 0.2f; return; }
        _mirrorPending = false;

        bool keepForDanger = (HasDanger && drawWeaponOnDanger) || _combatTarget != null;
        if (aArmed)
        {
            if (!combat.IsArmed) combat.DrawSword();
            _drewWeapon = false; // достал за Акером — сам по «безопасно» не убирает
        }
        else if (combat.IsArmed)
        {
            if (keepForDanger) _drewWeapon = true; // уберёт сам, когда станет тихо
            else combat.SheathSword();
        }

        if (aShield && HasShield) combat.DrawShield();
        else if (combat.IsShieldArmed && (!keepForDanger || !HasShield)) combat.SheathShield();
    }

    // ============ Блок ============

    bool HasShield => _loadout != null && _loadout.HasShield();
    bool CanWeaponBlock => _loadout != null && _loadout.CanWeaponBlock();

    bool TickBlock(out Vector3 look)
    {
        look = Vector3.zero;
        if (!blockEnabled || combat == null) { ReleaseBlock(); return false; }
        if (_coord == null) EnsureCoordinator();
        if (_coord == null || _allyEntry == null) { ReleaseBlock(); return false; }

        bool formation = Command == CompanionCommand.Follow || Command == CompanionCommand.Behind;
        _allyEntry.guardsPlayer = !guardPlayerOnlyInFormation || formation;
        _allyEntry.aker = Aker;

        Transform atk = _coord.GetAssignment(transform, out Vector3 from);
        if (atk == null) { ReleaseBlock(); return false; }

        GuardTarget = atk;
        look = FlatDir(from - transform.position);
        if (HasShield)
        {
            if (!combat.IsShieldArmed) combat.DrawShield();
            if (!combat.IsBlocking) combat.SetBlocking(true);
            _blockingByBrain = combat.IsBlocking;
        }
        else if (CanWeaponBlock)
        {
            // Блок древком: пул обороны меньше, чем у щита (WeaponData.weaponBlockGuardMult).
            if (!combat.IsArmed) combat.DrawSword();
            if (combat.IsArmed && !combat.IsBlocking) combat.SetBlocking(true);
            _blockingByBrain = combat.IsBlocking;
        }
        else if (parryIfNoShield && combat.IsArmed && atk != _lastParryTarget)
        {
            if (combat.TryParry()) _lastParryTarget = atk;
        }
        return look.sqrMagnitude > 0.01f;
    }

    void ReleaseBlock()
    {
        GuardTarget = null;
        _lastParryTarget = null;
        if (!_blockingByBrain) return;
        _blockingByBrain = false;
        if (combat != null) combat.SetBlocking(false);
    }

    // ============ Состояния ============

    void UpdateState()
    {
        float d = DistanceToAker;
        switch (State)
        {
            case FollowState.Approach:
                if (d <= comfortDistance) EnterState(FollowState.Hold);
                break;
            case FollowState.TooClose:
                if (d >= minFollowDistance + closeExitMargin) EnterState(FollowState.Hold);
                break;
            default: // Hold и первый кадр после NoTarget
                if (d > maxFollowDistance) EnterState(FollowState.Approach);
                else if (d < minFollowDistance) EnterState(FollowState.TooClose);
                else if (State == FollowState.NoTarget) EnterState(FollowState.Hold);
                break;
        }
    }

    void EnterState(FollowState s)
    {
        State = s;
        _strolling = false;
        _nextIdleAction = Time.time + Random.Range(idleActionMin, idleActionMax);
        _nextOrbitFlip = Time.time + Random.Range(orbitFlipMin, orbitFlipMax);
        _nextLookTime = 0f;
        ClearPath();
    }

    // Дальше 10 м: подойти на comfortDistance. Шагом, чуть дальше — бегом, далеко — спринт.
    Vector3 DoApproach(out int gait)
    {
        float over = DistanceToAker - maxFollowDistance;
        gait = DistanceToAker >= sprintDistance ? 3 : (over >= runExtraDistance ? 2 : 1);

        Vector3 away = -FlatDir(Aker.position - transform.position);
        if (away.sqrMagnitude < 0.01f) away = -transform.forward;
        Vector3 goal = Aker.position + away * comfortDistance;
        return MoveToward(goal, true);
    }

    // Ближе 5 м: лёгкое движение по кругу и чуть наружу, поглядывает по сторонам.
    Vector3 DoTooClose(out int gait)
    {
        gait = 1;
        if (Time.time >= _nextOrbitFlip)
        {
            _orbitSign = -_orbitSign;
            _nextOrbitFlip = Time.time + Random.Range(orbitFlipMin, orbitFlipMax);
        }

        Vector3 away = FlatDir(transform.position - Aker.position);
        if (away.sqrMagnitude < 0.01f) away = transform.forward;
        Vector3 tangent = Vector3.Cross(Vector3.up, away) * _orbitSign;
        Vector3 dir = (away * 0.6f + tangent * 0.8f).normalized;

        // упёрся в непроходимое — идём в другую сторону по кругу
        if (!IsWalkable(transform.position + dir * 1.5f))
        {
            _orbitSign = -_orbitSign;
            dir = (away * 0.3f - tangent * 0.95f).normalized;
            if (!IsWalkable(transform.position + dir * 1.5f)) dir = Vector3.zero;
        }
        return dir;
    }

    // 5–10 м: держит дистанцию, иногда переступает на пару метров или просто оглядывается.
    Vector3 DoHold(out int gait)
    {
        gait = 1;
        if (_strolling)
        {
            Vector3 to = _strollTarget - transform.position;
            to.y = 0f;
            if (to.magnitude < 0.6f || Time.time >= _strollEnd)
            {
                _strolling = false;
                _nextIdleAction = Time.time + Random.Range(idleActionMin, idleActionMax);
                return Vector3.zero;
            }
            return to.normalized;
        }

        if (Time.time >= _nextIdleAction)
        {
            _nextIdleAction = Time.time + Random.Range(idleActionMin, idleActionMax);
            if (Random.value < strollChance && TryPickStroll(out Vector3 target))
            {
                _strolling = true;
                _strollTarget = target;
                _strollEnd = Time.time + strollTimeout;
            }
            else
            {
                _nextLookTime = 0f; // просто оглядеться сейчас
            }
        }
        return Vector3.zero;
    }

    bool TryPickStroll(out Vector3 target)
    {
        float lo = minFollowDistance + 0.7f;
        float hi = maxFollowDistance - 0.7f;
        for (int i = 0; i < 6; i++)
        {
            float ang = Random.Range(0f, 360f);
            float len = Random.Range(strollMinLength, strollMaxLength);
            Vector3 p = transform.position + Quaternion.Euler(0f, ang, 0f) * Vector3.forward * len;
            Vector3 fromAker = p - Aker.position;
            fromAker.y = 0f;
            float d = fromAker.magnitude;
            if (d < lo || d > hi) continue;
            if (!IsWalkable(p)) continue;
            target = p;
            return true;
        }
        target = transform.position;
        return false;
    }

    // ============ Движение к точке (Pathfinder + прямой fallback) ============

    Vector3 MoveToward(Vector3 goal, bool allowPath)
    {
        Vector3 dest = goal;

        Pathfinder pf = allowPath && usePathfinder ? GetPathfinder() : null;
        if (pf != null && pf.IsReady && pf.ContainsWorld(transform.position) && pf.ContainsWorld(goal))
        {
            _repathTimer -= Time.deltaTime;
            bool need = _path.Count == 0 || _pathIndex >= _path.Count
                     || _repathTimer <= 0f
                     || FlatSqr(goal, _lastGoal) > repathGoalMove * repathGoalMove;
            if (need)
            {
                _repathTimer = repathInterval;
                _lastGoal = goal;
                Vector3 pfGoal = pf.NearestWalkableWorld(goal, out bool found);
                if (!found) pfGoal = goal;
                if (pf.TryFindPath(transform.position, pfGoal, _path))
                    _pathIndex = 0;
                else
                    ClearPath(); // пути нет / уже на месте — идём напрямую
            }

            if (_path.Count > 0 && _pathIndex < _path.Count)
            {
                Vector3 wp = _path[_pathIndex];
                while (FlatSqr(transform.position, wp) <= waypointArrive * waypointArrive)
                {
                    _pathIndex++;
                    if (_pathIndex >= _path.Count) break;
                    wp = _path[_pathIndex];
                }
                if (_pathIndex < _path.Count) dest = wp;
            }
        }

        return FlatDir(dest - transform.position);
    }

    Pathfinder GetPathfinder()
    {
        if (pathfinder == null && Time.time >= _nextPathfinderSearch)
        {
            _nextPathfinderSearch = Time.time + 2f;
            pathfinder = FindObjectOfType<Pathfinder>();
        }
        return pathfinder;
    }

    void ClearPath()
    {
        _path.Clear();
        _pathIndex = 0;
        _repathTimer = 0f;
        _lastGoal = new Vector3(1e9f, 0f, 1e9f);
    }

    bool IsWalkable(Vector3 p)
    {
        if (!usePathfinder) return true;
        Pathfinder pf = GetPathfinder();
        if (pf == null || !pf.IsReady || !pf.ContainsWorld(p)) return true; // данных нет — не мешаем
        return pf.IsWalkableWorld(p);
    }

    // ============ Взгляд ============

    bool AlertLook => HasDanger || (combat != null && combat.IsArmed);

    Vector3 ComputeLook(Vector3 moveDir, bool moving, int gait)
    {
        // спринт: смотрим по ходу (мотор всё равно разворачивает корпус)
        if (moving && gait >= 3) return moveDir;
        if (AlertLook) return ComputeScanLook(moveDir, moving);
        return ComputeIdleLook(moveDir, moving);
    }

    // Опасность или оружие: смотрит по сторонам, часто — на угрозу.
    Vector3 ComputeScanLook(Vector3 moveDir, bool moving)
    {
        if (Time.time >= _nextLookTime)
        {
            _nextLookTime = Time.time + Random.Range(scanIntervalMin, scanIntervalMax);

            if (Threat != null && Random.value < scanAtThreatChance)
            {
                Vector3 to = FlatDir(Threat.position - transform.position);
                if (to.sqrMagnitude > 0.01f) { _lookDir = to; return _lookDir; }
            }

            Vector3 baseDir;
            if (Threat != null) baseDir = FlatDir(Threat.position - transform.position);
            else if (moving) baseDir = moveDir;
            else baseDir = transform.forward;
            if (baseDir.sqrMagnitude < 0.01f) baseDir = Vector3.forward;

            _lookDir = Quaternion.Euler(0f, Random.Range(-scanArc, scanArc), 0f) * baseDir.normalized;
        }
        return _lookDir;
    }

    // Спокойно: идёт — смотрит по ходу, стоит — иногда косится на Акера или в сторону.
    Vector3 ComputeIdleLook(Vector3 moveDir, bool moving)
    {
        if (moving)
        {
            _lookDir = moveDir;
            _nextLookTime = Time.time + 0.5f;
            return _lookDir;
        }

        if (Time.time >= _nextLookTime)
        {
            _nextLookTime = Time.time + Random.Range(glanceIntervalMin, glanceIntervalMax);
            Vector3 toAker = Aker != null ? FlatDir(Aker.position - transform.position) : Vector3.zero;
            if (toAker.sqrMagnitude > 0.01f && Random.value < glanceAtAkerChance)
                _lookDir = toAker;
            else
                _lookDir = Quaternion.Euler(0f, Random.Range(-120f, 120f), 0f) * FlatDirOrForward(transform.forward);
        }
        return _lookDir;
    }

    // ============ Угрозы ============

    void TickThreats()
    {
        if (Time.time < _nextThreatEval) return;
        _nextThreatEval = Time.time + threatEvalInterval;

        if (Time.time >= _nextRescan)
        {
            _nextRescan = Time.time + threatRescanInterval;
            _perceptions = FindObjectsOfType<NpcPerception>();
        }

        Transform best = null;
        float bestDist = float.PositiveInfinity;
        Vector3 me = transform.position;

        for (int i = 0; i < _perceptions.Length; i++)
        {
            NpcPerception p = _perceptions[i];
            if (p == null || !p.isActiveAndEnabled) continue;
            Transform t = p.transform;
            if (t == transform || t.IsChildOf(transform)) continue;
            if (t == Aker || (Aker != null && t.IsChildOf(Aker))) continue;
            if (t.GetComponentInParent<SkamiusBrain>() != null) continue;

            PlayerResources res;
            if (t.TryGetComponent(out res) && res.IsDead) continue;

            Vector3 d = t.position - me;
            d.y = 0f;
            float dist = d.magnitude;

            bool alerted = p.IsLocked || p.SeesPlayer || p.Notice01 >= noticeThreshold;
            bool dangerous = dist <= dangerRadius || (alerted && dist <= alertedRadius);
            if (!dangerous) continue;

            if (dist < bestDist) { bestDist = dist; best = t; }
        }

        Threat = best;
        ThreatDistance = bestDist;
        HasDanger = best != null;
        if (HasDanger) _lastDangerTime = Time.time;
    }

    // Только достать/убрать оружие. Никаких атак, целей и блоков.
    void TickCombatReadiness()
    {
        if (combat == null) return;

        if (HasDanger)
        {
            if (drawWeaponOnDanger && !combat.IsArmed && Time.time >= _nextDrawTry)
            {
                _nextDrawTry = Time.time + 2f;
                combat.DrawSword();
                _drewWeapon = combat.IsArmed;
            }
        }
        else if (sheathWhenSafe && _drewWeapon && combat.IsArmed && _combatTarget == null
                 && Time.time - _lastDangerTime >= sheathAfterSafeSeconds
                 && !combat.IsInAttackPipeline && !combat.IsBlocking
                 && !(mirrorPlayerWeapons && _akerCombat != null && _akerCombat.IsArmed))
        {
            combat.SheathSword();
            _drewWeapon = false;
        }
        else if (!combat.IsArmed)
        {
            _drewWeapon = false;
        }
    }

    // ============ Акер ============

    void ResolveAker()
    {
        _nextAkerCheck = Time.time + 0.5f;
        Aker = ResolveAker(transform.position, transform);
        CacheAker();
    }

    /// <summary>
    /// Реальный игрок (Акер): ближайший из PlayerRegistry, потом тег Player, потом PlayerMovement3D —
    /// исключая self и любые объекты с SkamiusBrain (другие напарники). Нет — null.
    /// </summary>
    public static Transform ResolveAker(Vector3 from, Transform self)
    {
        Transform best = null;
        float bestSq = float.PositiveInfinity;

        PlayerRegistry reg = PlayerRegistry.Instance;
        if (reg != null)
        {
            IReadOnlyList<Transform> list = reg.Players;
            for (int i = 0; i < list.Count; i++)
                Consider(list[i], self, from, ref best, ref bestSq);
            if (best != null) return best;
        }

        GameObject[] tagged = null;
        try { tagged = GameObject.FindGameObjectsWithTag("Player"); }
        catch (UnityException) { }
        if (tagged != null)
        {
            for (int i = 0; i < tagged.Length; i++)
                Consider(tagged[i].transform, self, from, ref best, ref bestSq);
            if (best != null) return best;
        }

        PlayerMovement3D[] movers = FindObjectsOfType<PlayerMovement3D>();
        for (int i = 0; i < movers.Length; i++)
            Consider(movers[i].transform, self, from, ref best, ref bestSq);
        return best;
    }

    static void Consider(Transform t, Transform self, Vector3 from, ref Transform best, ref float bestSq)
    {
        if (t == null || t == self) return;
        if (!t.gameObject.activeInHierarchy) return;
        if (t.GetComponentInParent<SkamiusBrain>() != null) return; // напарники — не Акер
        float sq = (t.position - from).sqrMagnitude;
        if (sq < bestSq) { bestSq = sq; best = t; }
    }

    /// <summary>Сменить цель вручную (по умолчанию — Акер).</summary>
    public void SetFollowTarget(Transform target)
    {
        Aker = target;
        _nextAkerCheck = Time.time + 5f;
        CacheAker();
    }

    // ============ PlayerRegistry ============

    void TickRegistration()
    {
        if (!_wantRegistered) return;
        if (Time.time < _nextRegCheck) return;
        _nextRegCheck = Time.time + 0.5f;

        if (!IsRegistered)
        {
            TryRegister();
            return;
        }

        // Если Акер зарегистрировался позже нас — переставляемся за ним,
        // иначе PlayerRegistry.ResolvePrimary() вернёт Skamius.
        if (registerAfterAker && Aker != null)
        {
            PlayerRegistry reg = PlayerRegistry.Instance;
            if (reg == null) { IsRegistered = false; return; }
            int me = IndexOf(reg, transform);
            int ak = IndexOf(reg, Aker);
            if (me < 0) { IsRegistered = false; return; }
            if (ak >= 0 && me < ak)
            {
                reg.Unregister(transform);
                reg.Register(transform);
            }
        }
    }

    void TryRegister()
    {
        if (!_wantRegistered || IsRegistered) return;

        if (registerAfterAker && Aker == null) return; // подождём, пока появится Акер

        PlayerRegistry reg = PlayerRegistry.Instance;
        if (reg == null)
        {
            GameObject go = new GameObject("PlayerRegistry");
            reg = go.AddComponent<PlayerRegistry>(); // Awake сразу выставит Instance
        }

        if (registerAkerIfMissing && Aker != null && IndexOf(reg, Aker) < 0)
            reg.Register(Aker);

        reg.Register(transform);
        IsRegistered = IndexOf(reg, transform) >= 0;
    }

    void Unregister()
    {
        if (!IsRegistered) return;
        IsRegistered = false;
        if (PlayerRegistry.Instance != null)
            PlayerRegistry.Instance.Unregister(transform);
    }

    static int IndexOf(PlayerRegistry reg, Transform t)
    {
        IReadOnlyList<Transform> list = reg.Players;
        for (int i = 0; i < list.Count; i++)
            if (list[i] == t) return i;
        return -1;
    }

    // ============ Прочее ============

    void StopMoving()
    {
        if (locomotion != null) locomotion.SetMove(Vector3.zero, 1, false);
    }

    void WarnAboutPlayerScripts()
    {
        List<string> found = null;
        MonoBehaviour[] all = GetComponentsInChildren<MonoBehaviour>(true);
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] == null) continue;
            string n = all[i].GetType().Name;
            for (int k = 0; k < PlayerInputScriptNames.Length; k++)
            {
                if (n != PlayerInputScriptNames[k]) continue;
                if (found == null) found = new List<string>();
                if (!found.Contains(n)) found.Add(n);
            }
        }
        if (found != null)
            Debug.LogWarning("SkamiusBrain: на префабе есть скрипты игрока, которые читают ввод/камеру: "
                + string.Join(", ", found)
                + ". Skamius будет реагировать на клавиатуру. Замени на голые HumanoidLocomotion/HumanoidCombat. "
                + "(Движение мозг перебивает в LateUpdate, но перекат/уклон/заклинания по клавишам останутся.)", this);
    }

    static Vector3 FlatDir(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude > 0.0001f ? v.normalized : Vector3.zero;
    }

    static Vector3 FlatDirOrForward(Vector3 v)
    {
        Vector3 d = FlatDir(v);
        return d.sqrMagnitude > 0.01f ? d : Vector3.forward;
    }

    static float FlatDist(Vector3 a, Vector3 b) => Mathf.Sqrt(FlatSqr(a, b));

    static float FlatSqr(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x, dz = a.z - b.z;
        return dx * dx + dz * dz;
    }

    void OnDrawGizmosSelected()
    {
        if (!drawGizmos) return;
        if (Aker != null)
        {
            DrawRing(Aker.position, minFollowDistance, new Color(1f, 0.6f, 0.1f, 0.9f));
            DrawRing(Aker.position, maxFollowDistance, new Color(0.2f, 0.9f, 0.3f, 0.9f));
            Gizmos.color = Color.white;
            Gizmos.DrawLine(transform.position + Vector3.up, Aker.position + Vector3.up);
        }
        if (GuardTarget != null)
        {
            Gizmos.color = Color.magenta;
            Gizmos.DrawLine(transform.position + Vector3.up * 1.2f, GuardTarget.position + Vector3.up * 1.2f);
        }
        if (Threat != null)
        {
            Gizmos.color = Color.red;
            Gizmos.DrawLine(transform.position + Vector3.up, Threat.position + Vector3.up);
        }
        if (_combatTarget != null)
        {
            Gizmos.color = new Color(1f, 0.5f, 0f);
            Gizmos.DrawLine(transform.position + Vector3.up * 1.1f, _combatTarget.position + Vector3.up * 1.1f);
            Gizmos.DrawWireSphere(_combatTarget.position + Vector3.up * 1.1f, 0.4f);
        }
        if (autoCombat)
        {
            DrawRing(transform.position, combatEngageRadius, new Color(1f, 0.2f, 0.2f, 0.5f));
            DrawRing(transform.position, combatCloseAwareness, new Color(1f, 0.6f, 0.2f, 0.5f));
        }
        Gizmos.color = Color.cyan;
        Gizmos.DrawLine(transform.position + Vector3.up * 1.5f, transform.position + Vector3.up * 1.5f + _lookDir * 2f);
        for (int i = _pathIndex; i < _path.Count; i++)
        {
            Gizmos.color = Color.yellow;
            Gizmos.DrawSphere(_path[i] + Vector3.up * 0.3f, 0.15f);
        }
    }

    static void DrawRing(Vector3 c, float r, Color col)
    {
        Gizmos.color = col;
        Vector3 prev = c + new Vector3(r, 0.1f, 0f);
        for (int i = 1; i <= 48; i++)
        {
            float a = i / 48f * Mathf.PI * 2f;
            Vector3 p = c + new Vector3(Mathf.Cos(a) * r, 0.1f, Mathf.Sin(a) * r);
            Gizmos.DrawLine(prev, p);
            prev = p;
        }
    }
}

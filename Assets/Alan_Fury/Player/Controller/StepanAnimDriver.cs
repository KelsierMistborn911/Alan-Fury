using UnityEngine;

/// <summary>
/// Подключает новые анимации Степана из AKER_A_K.controller, у которых нет входящих переходов:
/// Dodge, SNEAK IDLE / SNEAK_Walk, AKER_LEVITATE, STAGGER, FALL -> STAND_UP, BASH_1 -> BASH_2.
/// Контроллер не меняется: компонент сам вешается на персонажей с этим контроллером
/// и запускает состояния через HasState + CrossFadeInFixedTime по уже существующим флагам геймплея.
/// На контроллерах без этих состояний ничего не делает.
/// </summary>
[DisallowMultipleComponent]
public class StepanAnimDriver : MonoBehaviour
{
    const int BaseLayer = 0;

    static readonly int HDodge = Animator.StringToHash("Dodge");
    static readonly int HSneakIdle = Animator.StringToHash("SNEAK IDLE");
    static readonly int HSneakWalk = Animator.StringToHash("SNEAK_Walk");
    static readonly int HLevitate = Animator.StringToHash("AKER_LEVITATE");
    static readonly int HStagger = Animator.StringToHash("STAGGER");
    static readonly int HFall = Animator.StringToHash("FALL");
    static readonly int HStandUp = Animator.StringToHash("STAND_UP");
    static readonly int HBash1 = Animator.StringToHash("BASH_1");
    static readonly int HBash2 = Animator.StringToHash("BASH_2");
    static readonly int HBoxing = Animator.StringToHash("Boxing");
    static readonly int HShieldBlockAttack = Animator.StringToHash("Sword And Shield Block");
    static readonly int HPeaceIdle = Animator.StringToHash("Peace_idle 0");

    [Tooltip("Длительность перехода в новые состояния, с.")]
    public float fade = 0.08f;

    HumanoidLocomotion _loco;
    HumanoidCombat _combat;
    Animator _anim;
    InvestitureLight _investiture;

    bool _checked;
    bool _hasDodge, _hasSneak, _hasLevitate, _hasStagger, _hasFall, _hasBash;
    int _leftArmLayer = -1;

    bool _wasDodging;
    bool _wasShock;
    bool _wasUlt;
    bool _sneakActive;
    bool _deadHandled;
    bool _bashLatched;

    void Awake()
    {
        _loco = GetComponent<HumanoidLocomotion>();
        if (_loco == null) _loco = GetComponentInParent<HumanoidLocomotion>();
        _combat = GetComponent<HumanoidCombat>();
        if (_combat == null) _combat = GetComponentInParent<HumanoidCombat>();
        _anim = _loco != null && _loco.animator != null ? _loco.animator : GetComponentInChildren<Animator>();
        _investiture = GetComponent<InvestitureLight>();
        if (_investiture == null) _investiture = GetComponentInChildren<InvestitureLight>();
        if (_investiture == null && _loco != null) _investiture = _loco.investiture;
    }

    void CheckStates()
    {
        if (_anim == null || _anim.runtimeAnimatorController == null || !_anim.isInitialized) return;
        _checked = true;
        _hasDodge = _anim.HasState(BaseLayer, HDodge);
        _hasSneak = _anim.HasState(BaseLayer, HSneakIdle);
        _hasLevitate = _anim.HasState(BaseLayer, HLevitate);
        _hasStagger = _anim.HasState(BaseLayer, HStagger);
        _hasFall = _anim.HasState(BaseLayer, HFall);
        _leftArmLayer = _anim.GetLayerIndex("LeftArm");
        _hasBash = _leftArmLayer >= 0 && _anim.HasState(_leftArmLayer, HBash1);
    }

    static bool IsState(AnimatorStateInfo s, int hash) => s.shortNameHash == hash;

    bool BaseIs(int hash)
    {
        if (IsState(_anim.GetCurrentAnimatorStateInfo(BaseLayer), hash)) return true;
        return _anim.IsInTransition(BaseLayer) && IsState(_anim.GetNextAnimatorStateInfo(BaseLayer), hash);
    }

    bool InOneShot()
    {
        return BaseIs(HDodge) || BaseIs(HStagger) || BaseIs(HFall) || BaseIs(HStandUp);
    }

    void Cross(int hash, int layer)
    {
        _anim.CrossFadeInFixedTime(hash, fade, layer, 0f);
    }

    // LateUpdate идёт после аниматора: новые состояния перебивают старые (Boxing) уже после их запуска.
    void LateUpdate()
    {
        if (_anim == null || _loco == null) return;
        if (!_checked) CheckStates();
        if (!_checked) return;

        // Смерть: падение, и лежим — STAND_UP после смерти не проигрываем.
        if (_loco.IsDead)
        {
            if (_hasFall)
            {
                if (!_deadHandled)
                {
                    _deadHandled = true;
                    Cross(HFall, BaseLayer);
                }
                else if (BaseIs(HStandUp) || (!_anim.IsInTransition(BaseLayer) && !BaseIs(HFall)))
                {
                    _anim.Play(HFall, BaseLayer, 1f);
                }
            }
            return;
        }
        _deadHandled = false;

        bool ult = _investiture != null && _investiture.IsUltActive;

        // Уворот.
        bool dodging = _loco.IsDodging;
        if (_hasDodge && dodging && !_wasDodging && !ult)
            Cross(HDodge, BaseLayer);
        _wasDodging = dodging;

        // Удар по персонажу: лёгкий шок — STAGGER, тяжёлый — FALL -> STAND_UP.
        if (_combat != null)
        {
            bool shock = _combat.IsInShock;
            if (shock && !_wasShock && !dodging && !_loco.IsRolling && !ult)
            {
                float left = _combat.ShockRemaining;
                bool heavy = left > (_combat.shockLight + _combat.shockHeavy) * 0.5f;
                if (heavy && _hasFall) Cross(HFall, BaseLayer);
                else if (_hasStagger) Cross(HStagger, BaseLayer);
            }
            _wasShock = shock;
        }

        // Левитация (ульта InvestitureLight): держим AKER_LEVITATE, пока ульта активна.
        if (_hasLevitate)
        {
            if (ult)
            {
                if (!BaseIs(HLevitate)) Cross(HLevitate, BaseLayer);
            }
            else if (_wasUlt && BaseIs(HLevitate))
            {
                Cross(HPeaceIdle, BaseLayer);
            }
        }
        _wasUlt = ult;

        // Подкрадывание.
        if (_hasSneak && !ult)
        {
            bool sneaking = _loco.IsSneaking;
            bool inSneak = BaseIs(HSneakIdle) || BaseIs(HSneakWalk);
            if (sneaking)
            {
                _sneakActive = true;
                if (!inSneak && !dodging && !_loco.IsRolling && !InOneShot())
                {
                    bool moving = _loco.DesiredMoveDir.sqrMagnitude > 0.01f;
                    Cross(moving && _anim.HasState(BaseLayer, HSneakWalk) ? HSneakWalk : HSneakIdle, BaseLayer);
                }
            }
            else if (_sneakActive)
            {
                _sneakActive = false;
                if (inSneak) Cross(HPeaceIdle, BaseLayer);
            }
        }

        // Удар щитом: старые Boxing / Sword And Shield Block на слое LeftArm заменяем на BASH_1 -> BASH_2.
        if (_hasBash)
        {
            var cur = _anim.GetCurrentAnimatorStateInfo(_leftArmLayer);
            bool inNewBash = IsState(cur, HBash1) || IsState(cur, HBash2);
            bool oldBash = IsState(cur, HBoxing) || IsState(cur, HShieldBlockAttack);
            if (_anim.IsInTransition(_leftArmLayer))
            {
                var next = _anim.GetNextAnimatorStateInfo(_leftArmLayer);
                oldBash |= IsState(next, HBoxing) || IsState(next, HShieldBlockAttack);
                inNewBash |= IsState(next, HBash1) || IsState(next, HBash2);
            }
            if (oldBash && !inNewBash)
            {
                if (!_bashLatched)
                {
                    _bashLatched = true;
                    _anim.CrossFadeInFixedTime(HBash1, 0.05f, _leftArmLayer, 0f);
                }
            }
            else if (!oldBash)
            {
                _bashLatched = false;
            }
        }
    }
}

/// <summary>Вешает StepanAnimDriver на персонажей с контроллером, где есть состояние Dodge (игрок, Skamius). Проверка раз в полсекунды.</summary>
public class StepanAnimDriverRunner : MonoBehaviour
{
    float _next;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (FindObjectOfType<StepanAnimDriverRunner>() != null) return;
        var go = new GameObject("StepanAnimDriver (auto)");
        DontDestroyOnLoad(go);
        go.hideFlags = HideFlags.HideInHierarchy;
        go.AddComponent<StepanAnimDriverRunner>();
    }

    void Update()
    {
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + 0.5f;
        var locos = FindObjectsOfType<HumanoidLocomotion>();
        for (int i = 0; i < locos.Length; i++)
        {
            var l = locos[i];
            if (l == null || l.GetComponent<StepanAnimDriver>() != null) continue;
            var a = l.animator != null ? l.animator : l.GetComponentInChildren<Animator>();
            if (a == null || a.runtimeAnimatorController == null || !a.isInitialized) continue;
            if (!a.HasState(0, Animator.StringToHash("Dodge"))) continue;
            l.gameObject.AddComponent<StepanAnimDriver>();
        }
    }
}

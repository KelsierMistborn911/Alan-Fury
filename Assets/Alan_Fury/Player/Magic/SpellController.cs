using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Применение записанных формул. Рука: инстант по ЛКМ; столб — 1 включает прицел по клеткам, клик ставит.
/// </summary>
public class SpellController : MonoBehaviour
{
    public SpellSlots slots;
    public SpellComposer composer;
    public PlayerResources resources;
    public PlayerLoadout loadout;
    public HumanoidCombat combat;
    public MapGrid mapGrid;

    [Header("Лечение ↑←↑")]
    public float healBase = 40f;
    public float healPerMana = 0.8f;

    [Header("Столб ↓←→")]
    public int pillarCellRadius = 1;
    public float pillarDuration = 4f;
    public float pillarRange = 18f;

    [Header("Вспышка ↑↑↑")]
    public float flashRadius = 8f;
    public float flashStun = 1.2f;
    public float flashBlind = 2f;
    public float flashFear = 25f;
    public float flashGhostDamage = 8f;

    [Header("Гравилуч ←↑←")]
    [Tooltip("Пусто — найдётся или добавится на этом объекте. Заряды, урон, импульс — в самом GravityBeam.")]
    public GravityBeam gravityBeam;
    [Tooltip("Быстрый слот «Луч» (SkamiusBeamLink, QuickSlotBar Q1) включён: ЛКМ стреляет лучом Скамиуса (из его рук, его мана и заряды). Скамиуса нет — луч из рук Акера.")]
    public bool beamSlotUsesSkamius = true;
    [Tooltip("Мана формулы для луча из быстрого слота (как manaCost слота Q1).")]
    public float beamSlotMana = 15f;

    SkamiusBrain _beamBrain;
    float _nextBeamBrainLookup;
    GravityBeam _activeBeam;

    /// <summary>Луч, которым сейчас управляет ЛКМ (Скамиуса или свой) — для HUD.</summary>
    public GravityBeam ActiveBeam => _activeBeam != null ? _activeBeam : gravityBeam;

    public bool IsAiming { get; private set; }
    public SpellChannel AimChannel { get; private set; }

    Camera _cam;
    Animator _anim;
    Vector2Int[] _preview = new Vector2Int[0];
    Mesh _aimMesh;
    Material _aimMat;
    readonly List<Vector3> _aimVerts = new List<Vector3>(64);
    readonly List<int> _aimTris = new List<int>(96);
    readonly HashSet<Vector2Int> _aimSet = new HashSet<Vector2Int>();

    void Awake()
    {
        if (slots == null) slots = GetComponent<SpellSlots>();
        if (composer == null) composer = GetComponent<SpellComposer>();
        if (resources == null) resources = GetComponent<PlayerResources>();
        if (loadout == null) loadout = GetComponent<PlayerLoadout>();
        if (combat == null) combat = GetComponent<HumanoidCombat>();
        if (mapGrid == null) mapGrid = FindObjectOfType<MapGrid>();
        _cam = Camera.main;
        _anim = GetComponent<Animator>();
        if (gravityBeam == null) gravityBeam = GetComponent<GravityBeam>();
        if (gravityBeam == null) gravityBeam = gameObject.AddComponent<GravityBeam>();
        gravityBeam.onFired += OnBeamFired;
    }

    void OnDestroy()
    {
        if (gravityBeam != null) gravityBeam.onFired -= OnBeamFired;
    }

    void OnBeamFired(int charges)
    {
        FireAnim("SpellCast");
    }

    void CancelBeamCharge()
    {
        if (gravityBeam != null && gravityBeam.IsCharging) gravityBeam.CancelCharge();
        if (_activeBeam != null && _activeBeam != gravityBeam && _activeBeam.IsCharging) _activeBeam.CancelCharge();
    }

    GravityBeam ResolveSlotBeam()
    {
        if (beamSlotUsesSkamius)
        {
            if ((_beamBrain == null || !_beamBrain.isActiveAndEnabled) && Time.time >= _nextBeamBrainLookup)
            {
                _nextBeamBrainLookup = Time.time + 1f;
                _beamBrain = FindObjectOfType<SkamiusBrain>();
            }
            if (_beamBrain != null && _beamBrain.isActiveAndEnabled && !_beamBrain.IsDeadOrDown)
            {
                var b = _beamBrain.EnsureBeam();
                if (b != null) return b;
            }
        }
        return gravityBeam;
    }

    // Тот же ввод, что у формулы в руке, но для луча из быстрого слота.
    void TickSlotBeamInput()
    {
        var beam = ResolveSlotBeam();
        if (beam == null) return;
        if (_activeBeam != null && _activeBeam != beam && _activeBeam.IsCharging) _activeBeam.CancelCharge();
        _activeBeam = beam;
        if (!beam.IsCharging)
        {
            if (Input.GetMouseButtonDown(0))
            {
                if (beam != gravityBeam && beam.IsFiring)
                    return;
                if (beam.BeginCharge(beamSlotMana) && beam != gravityBeam)
                    GameMessages.SubtitleOnce("gravbeam-skamius", "Скамиус копит гравилуч", 6f);
            }
            return;
        }
        if (Input.GetMouseButtonDown(1)) { beam.CancelCharge(); return; }
        if (Input.GetMouseButtonUp(0) || !Input.GetMouseButton(0)) beam.Release();
    }

    // ЛКМ: нажал — копит (1 заряд сразу), держит — +1 заряд каждые chargeStepSeconds, отпустил — выстрел. ПКМ — отмена.
    void TickBeamInput(SpellChannel ch)
    {
        if (gravityBeam == null) return;
        var bind = slots.Get(ch);
        float invested = bind.manaInvested > 0f ? bind.manaInvested : 15f;
        if (!gravityBeam.IsCharging)
        {
            if (Input.GetMouseButtonDown(0)) gravityBeam.BeginCharge(invested);
            return;
        }
        if (Input.GetMouseButtonDown(1)) { gravityBeam.CancelCharge(); return; }
        if (Input.GetMouseButtonUp(0) || !Input.GetMouseButton(0)) gravityBeam.Release();
    }

    public bool BlocksMelee =>
        (slots != null && slots.IsHandMagicDrawn && (composer == null || !composer.IsComposing)) || IsAiming
        || (gravityBeam != null && gravityBeam.IsBusy)
        || (SkamiusBeamLink.Active && (slots == null || !slots.IsHandMagicDrawn));

    public void BeginUse(SpellChannel ch)
    {
        if (slots == null || !slots.HasBinding(ch)) return;
        var id = SpellBook.Resolve(slots.Get(ch).signs);
        if (SpellBook.NeedsGroundAim(id))
        {
            IsAiming = true;
            AimChannel = ch;
        }
    }

    public bool TryStow(SpellChannel ch)
    {
        if (slots == null || !slots.HasBinding(ch)) return false;
        if (IsAiming && AimChannel == ch) CancelAim();
        if (!SpellSlots.IsHand(ch)) return true;
        if (!slots.IsDrawn(ch)) return false;
        slots.TrySuspend(ch);
        return true;
    }

    public bool TryToggleAim(SpellChannel ch)
    {
        return TryStow(ch);
    }

    public void CancelAim()
    {
        IsAiming = false;
        _preview = new Vector2Int[0];
    }

    void TryAutoAim(SpellChannel ch)
    {
        if (IsAiming || slots == null || !slots.IsDrawn(ch)) return;
        var id = SpellBook.Resolve(slots.Get(ch).signs);
        if (SpellBook.NeedsGroundAim(id))
            BeginUse(ch);
    }

    void Update()
    {
        if (resources != null && resources.IsDead)
        {
            CancelAim();
            CancelBeamCharge();
            return;
        }
        // Набор знаков — не кастуем. Фокус в руке после записи формулы — кастуем.
        if (composer != null && composer.IsComposing
            && composer.Signs != null && composer.Signs.Count > 0
            && !composer.FormulaComplete)
        {
            CancelAim();
            CancelBeamCharge();
            return;
        }

        if (IsAiming)
        {
            if (slots == null || !slots.IsDrawn(AimChannel))
            {
                CancelAim();
                return;
            }
            UpdatePreview();
            if (Input.GetMouseButtonDown(1) || Input.GetKeyDown(KeyCode.Space))
            {
                TryStow(AimChannel);
                return;
            }
            if (Input.GetMouseButtonDown(0))
                CastFromSlot(AimChannel);
            return;
        }

        if (slots == null) return;
        TryAutoAim(SpellChannel.Hand1);
        TryAutoAim(SpellChannel.Hand2);

        bool beamInHand = false;
        if (slots.IsDrawn(SpellChannel.Hand1) || slots.IsDrawn(SpellChannel.Hand2))
        {
            var ch = slots.IsDrawn(SpellChannel.Hand1) ? SpellChannel.Hand1 : SpellChannel.Hand2;
            var id = SpellBook.Resolve(slots.Get(ch).signs);
            if (id == SpellId.GravityBeam)
            {
                beamInHand = true;
                TickBeamInput(ch);
            }
            else if (!SpellBook.NeedsGroundAim(id) && Input.GetMouseButtonDown(0))
                CastFromSlot(ch);
            _activeBeam = gravityBeam;
        }
        else if (SkamiusBeamLink.Active)
        {
            beamInHand = true;
            TickSlotBeamInput();
        }
        else _activeBeam = null;
        if (!beamInHand) CancelBeamCharge();

        if (slots.HasBinding(SpellChannel.Voice) && !QuickSlotBar.CapturesDigits &&
            (Input.GetKeyDown(KeyCode.Alpha3) || Input.GetKeyDown(KeyCode.Keypad3)))
        {
            var id = SpellBook.Resolve(slots.Get(SpellChannel.Voice).signs);
            if (SpellBook.NeedsGroundAim(id))
                BeginUse(SpellChannel.Voice);
            else
                CastFromSlot(SpellChannel.Voice);
        }

    }

    void LateUpdate()
    {
        DrawAimFrames();
    }

    void DrawAimFrames()
    {
        if (!IsAiming || mapGrid == null || _preview == null || _preview.Length == 0)
            return;
        EnsureAimMat();
        if (_aimMesh == null || _aimMat == null) return;

        _aimSet.Clear();
        for (int i = 0; i < _preview.Length; i++)
            _aimSet.Add(_preview[i]);

        _aimVerts.Clear();
        _aimTris.Clear();
        float half = mapGrid.TileSize * 0.5f;
        float w = Mathf.Clamp(0.05f, 0.01f, half * 0.35f);
        var col = new Color(0.80f, 0.66f, 0.30f, 0.32f);
        _aimMat.SetColor("_Color", col);
        if (_aimMat.HasProperty("_BaseColor")) _aimMat.SetColor("_BaseColor", col);
        if (_aimMat.HasProperty("_Color")) _aimMat.SetColor("_Color", col);

        for (int i = 0; i < _preview.Length; i++)
        {
            var cell = _preview[i];
            Vector3 p = mapGrid.CellCenterWorld(cell.x, cell.y);
            float y = p.y + 0.06f;
            float x0 = p.x - half, x1 = p.x + half;
            float z0 = p.z - half, z1 = p.z + half;
            if (!_aimSet.Contains(new Vector2Int(cell.x, cell.y - 1)))
                AddAimQuad(x0, z0, x1, z0 + w, y);
            if (!_aimSet.Contains(new Vector2Int(cell.x, cell.y + 1)))
                AddAimQuad(x0, z1 - w, x1, z1, y);
            if (!_aimSet.Contains(new Vector2Int(cell.x - 1, cell.y)))
                AddAimQuad(x0, z0 + w, x0 + w, z1 - w, y);
            if (!_aimSet.Contains(new Vector2Int(cell.x + 1, cell.y)))
                AddAimQuad(x1 - w, z0 + w, x1, z1 - w, y);
        }

        _aimMesh.Clear();
        if (_aimVerts.Count < 3) return;
        _aimMesh.SetVertices(_aimVerts);
        _aimMesh.SetTriangles(_aimTris, 0, false);
        _aimMesh.RecalculateBounds();
        Graphics.DrawMesh(_aimMesh, Matrix4x4.identity, _aimMat, 0);
    }

    void AddAimQuad(float x0, float z0, float x1, float z1, float y)
    {
        int b = _aimVerts.Count;
        _aimVerts.Add(new Vector3(x0, y, z0));
        _aimVerts.Add(new Vector3(x1, y, z0));
        _aimVerts.Add(new Vector3(x1, y, z1));
        _aimVerts.Add(new Vector3(x0, y, z1));
        _aimTris.Add(b + 0); _aimTris.Add(b + 2); _aimTris.Add(b + 1);
        _aimTris.Add(b + 0); _aimTris.Add(b + 3); _aimTris.Add(b + 2);
    }

    void EnsureAimMat()
    {
        if (_aimMesh == null)
        {
            _aimMesh = new Mesh { name = "PillarAimOverlay" };
            _aimMesh.MarkDynamic();
        }
        if (_aimMat != null) return;
        var sh = Shader.Find("Hidden/VisionCellOverlay");
        if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
        if (sh == null) sh = Shader.Find("Unlit/Color");
        if (sh == null) return;
        _aimMat = new Material(sh);
        _aimMat.renderQueue = 3000;
    }

    void CastFromSlot(SpellChannel ch)
    {
        if (slots == null) return;
        var bind = slots.Get(ch);
        if (!bind.occupied) return;
        var id = SpellBook.Resolve(bind.signs);
        if (id == SpellId.None) return;

        float cost = bind.manaInvested > 0f ? bind.manaInvested : 15f;
        if (id == SpellId.GravityBeam)
        {
            // Голос (3) — одиночный выстрел на 1 заряд в сторону курсора; мана — за заряд, внутри GravityBeam.
            if (gravityBeam != null) gravityBeam.FireNow(1, cost);
            CancelAim();
            return;
        }
        if (resources != null && !resources.HasMana(cost)) return;
        if (resources != null) resources.SpendMana(cost);

        switch (id)
        {
            case SpellId.SelfHealBurst:
                CastHeal(cost);
                break;
            case SpellId.LightPillar:
                CastPillar(cost);
                break;
            case SpellId.BlindFlash:
                CastFlash(cost);
                break;
        }
        FireAnim("SpellCast");
        if (id == SpellId.SelfHealBurst) FireAnim("Heal");
        CancelAim();
    }

    /// <summary>
    /// Мгновенный каст по id без записанной формулы (быстрые слоты Q1–Q4).
    /// Тратит ману, столб ставится в клетку под курсором. false — не хватило маны / мёртв.
    /// </summary>
    public bool CastQuick(SpellId id, float manaCost)
    {
        if (id == SpellId.None) return false;
        if (resources != null && resources.IsDead) return false;
        float cost = manaCost > 0f ? manaCost : 15f;
        if (resources != null && !resources.HasMana(cost)) return false;
        if (resources != null) resources.SpendMana(cost);

        switch (id)
        {
            case SpellId.SelfHealBurst:
                CastHeal(cost);
                break;
            case SpellId.LightPillar:
                _preview = new Vector2Int[0];
                CastPillar(cost);
                break;
            case SpellId.BlindFlash:
                CastFlash(cost);
                break;
        }
        FireAnim("SpellCast");
        if (id == SpellId.SelfHealBurst) FireAnim("Heal");
        return true;
    }

    void CastHeal(float invested)
    {
        float amount = healBase + invested * healPerMana;
        if (resources != null) resources.Heal(amount);
        DamagePopup.Spawn(transform.position + Vector3.up * 2.1f, amount, new Color(0.4f, 1f, 0.45f), " хил");
        BurstLight(transform.position + Vector3.up * 1.2f, new Color(0.7f, 1f, 0.75f), 3.2f, 10f, 0.45f);
    }

    void CastPillar(float invested)
    {
        if (mapGrid == null) mapGrid = FindObjectOfType<MapGrid>();
        if (_preview == null || _preview.Length == 0)
            UpdatePreview();
        if (_preview != null && _preview.Length > 0 && mapGrid != null)
        {
            var copy = new Vector2Int[_preview.Length];
            System.Array.Copy(_preview, copy, copy.Length);
            LightPillar.Spawn(mapGrid, copy, pillarDuration, invested);
            return;
        }
        if (!MouseGround(out Vector3 hit)) return;
        var p = LightPillar.Spawn(mapGrid, new[] { Vector2Int.zero }, pillarDuration, invested);
        p.transform.position = hit;
    }

    void CastFlash(float invested)
    {
        BurstLight(transform.position + Vector3.up * 1.4f, new Color(1f, 0.95f, 0.7f), 8f, 16f, 0.25f);
        float r = flashRadius + invested * 0.04f;
        var cols = Physics.OverlapSphere(transform.position, r);
        for (int i = 0; i < cols.Length; i++)
        {
            var root = cols[i].GetComponentInParent<Transform>();
            if (root == null) continue;
            if (cols[i].GetComponentInParent<PlayerResources>() != null) continue;

            var wolf = cols[i].GetComponentInParent<WerewolfStats>();
            var ghost = cols[i].GetComponentInParent<GhostStats>();
            var skel = cols[i].GetComponentInParent<SkeletonBrain>();
            if (wolf == null && ghost == null && skel == null) continue;

            var cc = CrowdControl.On(wolf != null ? (Component)wolf : ghost != null ? ghost : skel);
            if (cc != null)
            {
                cc.Blind(flashBlind);
                cc.Stun(flashStun);
            }
            if (wolf != null) wolf.AddFear(flashFear);
            if (ghost != null && ghost.IsAlive)
                ghost.TakeDamage(flashGhostDamage + invested * 0.2f, transform.position);
        }
    }

    void UpdatePreview()
    {
        _preview = new Vector2Int[0];
        if (mapGrid == null) mapGrid = FindObjectOfType<MapGrid>();
        if (mapGrid == null) return;
        if (!MouseGround(out Vector3 hit)) return;
        if ((hit - transform.position).sqrMagnitude > pillarRange * pillarRange) return;
        mapGrid.WorldToCell(hit, out int cx, out int cz);
        int rad = Mathf.Max(0, pillarCellRadius);
        int n = (rad * 2 + 1) * (rad * 2 + 1);
        var buf = new Vector2Int[n];
        int w = 0;
        for (int z = cz - rad; z <= cz + rad; z++)
            for (int x = cx - rad; x <= cx + rad; x++)
            {
                if (!mapGrid.InBounds(x, z)) continue;
                buf[w++] = new Vector2Int(x, z);
            }
        _preview = new Vector2Int[w];
        System.Array.Copy(buf, _preview, w);
    }

    bool MouseGround(out Vector3 hit)
    {
        hit = transform.position;
        if (_cam == null) _cam = Camera.main;
        if (_cam == null) return false;
        Ray ray = _cam.ScreenPointToRay(Input.mousePosition);
        var hits = Physics.RaycastAll(ray, 80f, ~0, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        bool found = false;
        for (int i = 0; i < hits.Length; i++)
        {
            if (hits[i].transform == transform || hits[i].transform.IsChildOf(transform))
                continue;
            if (hits[i].distance < best)
            {
                best = hits[i].distance;
                hit = hits[i].point;
                found = true;
            }
        }
        if (found) return true;
        var plane = new Plane(Vector3.up, new Vector3(0f, transform.position.y, 0f));
        if (!plane.Raycast(ray, out float dist)) return false;
        hit = ray.GetPoint(dist);
        return true;
    }

    void FireAnim(string name)
    {
        if (combat != null) combat.FireSpellTrigger(name);
        else if (_anim != null) _anim.SetTrigger(name);
    }

    static void BurstLight(Vector3 pos, Color color, float intensity, float range, float life)
    {
        var go = new GameObject("SpellBurst");
        go.transform.position = pos;
        var l = go.AddComponent<Light>();
        l.type = LightType.Point;
        l.color = color;
        l.intensity = intensity;
        l.range = range;
        l.shadows = LightShadows.None;
        var ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.Destroy(ball.GetComponent<Collider>());
        ball.transform.SetParent(go.transform, false);
        ball.transform.localScale = Vector3.one * Mathf.Max(1.2f, range * 0.12f);
        var r = ball.GetComponent<MeshRenderer>();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        if (r.material != null)
        {
            r.material.color = color;
            if (r.material.HasProperty("_BaseColor")) r.material.SetColor("_BaseColor", color);
        }
        Object.Destroy(go, life);
    }
}

# Быстрые слоты: две строки внизу экрана (Q переключает) — 2026-12-12, Borislav

## Запрос
Внизу экрана две строки квадратных слотов. Q переключает строки. Нижняя — пояс (4 клетки, расходники), по умолчанию в фокусе.
Верхняя — заклинания (чуть выше и «позади»), слева тусклая Q волшебным шрифтом. Поставить Q1 = лечение, Q2 = щит и т.д.
Q1 должен включать для Скамиуса луч (задача Skamius I).

## Что было
- Быстрых слотов/пояса в проекте не было (только сумка Inventory + InventoryUI на uGUI, SpellHud справа сверху, InvestitureHud справа снизу — оба OnGUI).
- Q = thrustKey (выпад) в CombatController3D; 1 меч, 2 щит, 3 голос, 4 фокус (SpellComposer).
- Луча Скамиуса в проекте ещё нет (SkamiusBrain.cs / Skamius.prefab не трогал, ими занят Skamius I).

## Что изменилось
- **Player/QuickSlotBar.cs** (новый, + .meta guid 8e845f0affcdf525527c6c2bc3606422): OnGUI-панель, висит на Player.prefab.
  - Нижняя строка (пояс, 4 слота, клавиши Z X V B, `beltKeys`): предметы из Inventory (`beltItems`, пустые добиваются расходниками с `CanUse`, напр. «Рог стаи»), иконка + количество; клавиша = Inventory.Use.
  - Верхняя строка (заклинания Q1–Q4): выше на 0.72 слота, меньше и тусклее, частично «за» поясом; слева тусклая «Q» (системный каллиграфический шрифт: Gabriola / Monotype Corsiva / Palatino… или свой `magicFont`), со свечением, ярче в режиме заклинаний.
  - Q (`toggleKey`) переключает фокус (плавная анимация, `focusSpeed`). В режиме заклинаний цифры 1–4 = Q1–Q4; после каста возврат на пояс (`autoReturnToBelt`) или через `idleReturnSeconds` = 6 с.
  - Слоты: Q1 «Лечение/Луч» (HealBeam), Q2 «Щит» (combat.ToggleShield), Q3 «Столб света» (в клетку под курсором, 20 маны), Q4 «Вспышка» (15 маны). Кулдаун-шторка, цена маны (красная, если не хватает), вспышка при касте, подсказка/тост над строкой + Debug.Log.
  - **Q1 → луч Скамиуса:** static `SkamiusBeamLink.Active` / `SkamiusBeamLink.Set(bool)` / событие `OnBeamToggled(bool)`; плюс `SendMessage("OnBeamSlot", bool, DontRequireReceiver)` всем SkamiusBrain на сцене; общее событие `QuickSlotBar.OnSpellSlotActivated(int slot, QuickSpellKind kind)`. При включении луча Акер ещё лечится (`healOnBeamOn`, 15 маны). Скамиус I подписывается на любое из этого — SkamiusBrain не менял.
  - Статики для боёвки: `QuickSlotBar.CapturesDigits`, `QuickSlotBar.ClaimsKey(key)`, `SpellRowActive`.
- **Magic/SpellController.cs** (CRLF): новый `public bool CastQuick(SpellId id, float manaCost)` (мгновенный каст по id: мана → лечение / столб под курсором / вспышка + анимация); голос на `3` не срабатывает, пока `QuickSlotBar.CapturesDigits`.
- **Magic/SpellComposer.cs**: `tap4` (фокусировка на 4) игнорируется при `CapturesDigits`; в Awake, как SpellHud, добавляется QuickSlotBar, если его нет (страховка к префабу).
- **Combat/CombatController3D.cs**: `thrustKey` Q → **G** (Q занята панелью); выпад не срабатывает, если thrustKey занят панелью (`ClaimsKey`); `TickWeaponToggleInput` выходит при `CapturesDigits` (1/2 не двигают меч/щит, пока включена строка заклинаний).
- **Prefab/Player.prefab**: компонент QuickSlotBar на корне (после CommandWheel), `thrustKey: 113 → 103` (Q → G).
- Бэкап: artifacts/backup-t87-quickslots/*.orig; копии: artifacts/буфер/ (QuickSlotBar.cs, SpellController.cs, SpellComposer.cs, CombatController3D.cs, Player.prefab); скрипт проверки: artifacts/quickslots-check/compile.ps1.

## Проверка
csc (Unity 2022.3.47f1, все рантайм-скрипты Assets/Alan_Fury, 160 файлов): 0 ошибок, с UNITY_EDITOR и без. В Play не проверялось.

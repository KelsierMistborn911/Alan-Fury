# Skamius.prefab — визуальная копия Акера для ИИ-напарника (2026-12-10, Lesovik)

## Запрос
Создать визуальную копию игрока для ИИ-напарника Skamius (колдун ведьмовского клинка): папка Assets/Alan_Fury/Player/Skamius/, копия Player.prefab → Skamius.prefab, материалы персонажа в серо-чёрную гамму (оружие и рюкзак не трогать), убрать драйверы ввода игрока, оставить только нужное для жизни; префаб не должен двигаться сам — управление внешним мозгом. Не коммитить.

## Созданные файлы (оригиналы Player.prefab и Materials/AKER/* НЕ менялись — хэш Player.prefab сверен)
- Assets/Alan_Fury/Player/Skamius/Skamius.prefab (+ .meta, новый GUID) — копия Assets/Alan_Fury/Player/Prefab/Player.prefab.
- Assets/Alan_Fury/Player/Skamius/Materials/ — 10 копий материалов AKER (шейдер ProPixelizer/PixelizedWithOutline, новые GUID в .mat.meta).
- Скрипты (.cs) не менялись. SkamiusBrain.cs / SkamiusSpawner.cs в той же папке — от Skamius I, не трогал.

## Материалы (цвет задаётся только _BaseColor: _BaseMap/_MainTex пустые, _PaletteLUT выключен COLOR_GRADING=0; вершинные цвета в AKER_T.fbx только белые/чёрные — тона не дают)
| Было (AKER) | Стало | _BaseColor было → стало |
|---|---|---|
| AKER1 (синяя ткань: BASA, ARMS, LEGS, HOOD, HipsL/R) | Skamius_Cloth | (0.04,0.24,0.47) синий → (0.16,0.165,0.18) уголь |
| AKER1 1 (белый, пояс) | Skamius_TrimLight | (1,1,1) → (0.50,0.50,0.52) светло-серый |
| AKER1 2 (золото: броня, грудь) | Skamius_Trim | (1,0.67,0) → (0.36,0.37,0.40) сланец |
| AKER1 3 (серебро, пояс) | Skamius_Metal | (0.75,0.74,0.73) → (0.27,0.27,0.29) вороная сталь |
| AKER1 5 (тёмно-коричневый: броня, пояс, грудь) | Skamius_LeatherDark | (0.10,0.09,0.04) → (0.05,0.05,0.055) почти чёрный |
| AKER1 6 (белый: голова, шлем) | Skamius_SkinHelm | (1,1,1) → (0.60,0.60,0.62) пепельный; эмиссия золотая (1,0.83,0) → 0 |
| AKER1 8 (серо-коричневый: наплечники, броня, шлем) | Skamius_Armor | (0.45,0.38,0.33) → (0.22,0.225,0.24) тёмный сланец |
| AKER1 9 (коричневый, броня) | Skamius_Leather | (0.44,0.33,0.17) → (0.12,0.12,0.13) |
| AKER1 12 (тёмно-коричневый: ступни, броня) | Skamius_Boots | (0.17,0.13,0.11) → (0.08,0.08,0.085) |
| AKER1 13 (красный акцент головы, 3-й слот HEAD) | Skamius_HeadAccent | (1,0.02,0.02) → (0.78,0.78,0.80); эмиссия голубая → (0.35,0.35,0.37) |

Переназначено 26 слотов (m_Modifications вложенного AKER_PREFAB) на 13 рендерерах: AKER_BASA, _ARMS, _LEGS, _FEET, _HEAD, _CHEST, _SHOULDERS, _HipsL1, _HipsR5, AKER_HOOD, AKER_HELM, AKER_ARMOR, AKER_BELT.
Не тронуты (оригинальные материалы): AKER SWORD, AKER SWORD_Sheathed, AKER_SHIELD, AKER_SHIELD_Sheathed (оружие), AKER_BAG (рюкзак), меши удара NEANA_SLASH/Thrust ×8 (визуал SwordAttackVisual), капсула Body (выключенный MeshRenderer, URP Lit).

## Компоненты корня
- PlayerMovement3D → HumanoidLocomotion (тот же fileID, сменён m_Script; все настройки мотора сохранены, убрано поле dodgeDoubleTapWindow).
- CombatController3D → HumanoidCombat (тот же fileID; убраны targeting и клавиши; combatLingerSeconds 15→10 и sheathAfterPeaceSeconds 0→60 — значения, которые CombatController3D ставил в Awake).
- Удалены (блок MonoBehaviour + строка m_Component): NetworkObject, NetworkTransform, NetworkPlayer, PlayerTargeting, PlayerStatsHUD, PlayerVision, SpellSlots, SpellComposer, SpellHud, InvestitureLight, InvestitureHud, StealthDebugIcon, Inventory, LocalLightNature.
- Оставлены: Transform, CharacterController, CapsuleCollider (корень + Body), PlayerResources, PlayerLoadout (SwordData/ShieldData), PlayerStance, WeaponVisual, MeleeAction, WeaponHitbox, SwordAttackVisual, MapBoundary, Animator (в модели), ObjectRenderSnapable ×9, Light (выключен) + UniversalAdditionalLightData, пустые LineRenderer/SpriteRenderer (как у игрока), дочерний Point Light (выключен).
- Корень: имя Player → Skamius, тег Player → Untagged (FindGameObjectWithTag("Player") используют PlayerSpawnPoint, PlayerRegistry.ResolvePrimary, TrackMark, DeerPerception и др. — иначе Skamius могли принять за игрока). Слой 6 Player оставлен (по нему WeaponHitbox врагов находит цели).
- Висячих fileID нет (проверено скриптом). Сам префаб не двигается: HumanoidLocomotion без SetMove стоит; HumanoidCombat ввод не читает.

## Оговорки
- PlayerResources пишет игроковые субтитры/лог урона («Вы ранены», «Вы устали» …) — при уроне по Skamius они тоже появятся. Скрипт не менял.
- SkamiusBrain на префаб не вешал (не моя задача); его надо добавить отдельно.
- Unity нужно переключить в фокус, чтобы импортировал новые файлы.

## Дополнение (23:1x МСК): почему Skamius не появлялся
Запрос: Skamius не появился на карте — повесить SkamiusBrain на префаб, проверить компоненты, при необходимости создать SkamiusSpawner в сцене.
Причины: (1) SkamiusBrain не был на Skamius.prefab; (2) SkamiusSpawner не был ни в одной сцене (SampleScene, DEMKA, RegionMap) — спавнить было некому; RuntimeInitializeOnLoadMethod/Resources.Load в скриптах нет.
Что сделано:
- Skamius.prefab: добавлен MonoBehaviour SkamiusBrain (fileID 7390000000000001, GUID скрипта 6c1f0b96d1fa0b246bacf8ebd7dda7fc) на корень; locomotion → HumanoidLocomotion, combat → HumanoidCombat, остальные поля = значения по умолчанию из .cs. YAML: 70 блоков, fileID уникальны, висячих ссылок нет.
- SampleScene.unity: новый корневой объект SkamiusSpawner (GameObject/Transform/SkamiusSpawner, fileID 8800000000002001..3, GUID скрипта 7f129c21ec7793d46af8b4745c05bdbc), skamiusPrefab → Skamius.prefab (GUID 68c2a660eab6427ab01e52073d2cf72e), дефолтные параметры (через 1 с, 4 м от Акера, угол 135°). Добавлен в SceneRoots. Остальная сцена не менялась. Сцена выбрана как основная (первая в Build Settings, открыта в Unity). DEMKA и RegionMap не трогал.
- Бэкапы: artifacts/backup-skamius-spawner/ (SampleScene.unity.orig, Skamius.prefab.orig). Скрипты .cs не менялись.

## Дополнение 2 (23:2x МСК): MissingReferenceException «variable skamiusPrefab of SkamiusSpawner doesn't exist anymore»
Диагностика: Skamius.prefab на диске валиден (разобран yaml: 70 блоков, владельцы/дети/ссылки сходятся, корень Skamius, SkamiusBrain на корне), GUID .meta = 68c2a660eab6427ab01e52073d2cf72e, ссылка в SampleScene.unity: skamiusPrefab: {fileID: 100100000, guid: 68c2a660..., type: 3} — верная (100100000 = корень префаб-ассета). В Editor.log префаб импортируется без ошибок, ошибок YAML/GUID нет. Другого SkamiusSpawner в сценах нет. Скрипты Destroy префаба не вызывают.
Причина: новый SkamiusSpawner.cs (Skamius I) берёт префаб один раз в начале корутины, потом без таймаута ждёт Акера (в SampleScene он появляется после Host/стриминга). За это время ссылка стала битой, а локальная переменная prefab осталась старой — на ней и упал GetComponent в FootOffset.
Исправление: SkamiusSpawner.cs — после «Акер найден» префаб запрашивается заново (prefab = ResolvePrefab(): поле → AssetDatabase → Resources), при неудаче — понятный warning и выход. Бэкап: artifacts/backup-skamius-spawner/SkamiusSpawner.cs.orig, копия: artifacts/буфер/skamius/SkamiusSpawner.cs. Префаб и сцену не менял.

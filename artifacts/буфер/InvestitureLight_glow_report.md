# Отчёт: свечение паладина / InvestitureLight

Проект: `C:\Users\XPC\Alan Fury` (ветка `main`).  
Дата снятия: 26 ноября 2026, Europe/Moscow.  
Режим: только чтение. Код, префабы, материалы и сцены не менялись.  
Активный игровой префаб: `Assets\Alan_Fury\Player\Prefab\Player.prefab` (есть незакоммиченные локальные правки; по diff это не свет, а добавленный компонент, похоже StealthDebugIcon).  
Игрок в сценах не лежит инстансом с оверрайдами: `SampleScene` и `DEMKA` ссылаются на этот префаб как `PlayerPrefab` (спавн). Значения берутся из префаба.

## Краткий вывод: почему светится «сам по себе»

Ожидание: свечение только при удержании R и росте белого слоя (`Absorbed` / `AbsorbLevel`).  
Факт: визуал завязан на **жёлтую шкалу `currentFill`**, которая **сама копится без ввода**, плюс на префабе уже висят **постоянные Point Light**.

Вероятные причины, по убыванию:

1. **Логика `UpdateVisual` (главное расхождение с задумкой).** Свечение лица и runtime-точечный свет считаются от `CurrentLevel` / `currentFill`, а не от `Absorbed`. Шкала растёт сама со скоростью `fillPerSecond = 0.08` (~1 уровень за 12.5 с). После первого уровня `faceK` уже не меньше 0.25 и дальше только растёт, пока шкала полная. Удержание R для этого не нужно. `Absorbed` лишь поднимает нижнюю планку `faceK`, если белый слой уже есть.
2. **Постоянные Light на префабе Player (свечение с нулевой секунды).** Дочерний объект `Point Light`: включён, intensity **80**, range **250**, позиция (0, 10, 0). На корне `Player` ещё один Point Light: включён, intensity **1**, range **10**, плюс `LocalLightNature`. В `SampleScene` направленный свет сцены **выключен** (`m_Enabled: 0`), поэтому персонаж таскает за собой собственное яркое освещение всегда.
3. **Запечённый `_EmissionColor` на частях модели** (голова, меч, щит, слот 0 шлема) — материалы `AKER1 6` (золото) и `AKER1 13` (голубой) с ненулевым emission. `InvestitureLight` управляет только инстансом слота 0 **шлема** (`AKER_HELM`), не головой. Оговорка: шейдер ProPixelizer множит цвет на карту `_Emission`, карта не назначена; ключевое слово `_EMISSION` для этого шейдера невалидно. Запечённый emission может быть слаб или не виден, но цвет в ассетах задан.
4. **`faceRenderer` указывает на шлем, не на голову.** Даже «правильное» свечение инвеституры рисуется на `AKER_HELM`. Голова (`AKER_BASA_HEAD`) живёт своими материалами.

---

## 1. Связанные скрипты

| Файл | Роль |
|---|---|
| `Assets\Alan_Fury\Player\Magic\InvestitureLight.cs` | Основная система: шкала, впитывание по R, ульта, emission шлема, runtime Point Light |
| `Assets\Alan_Fury\Player\Magic\InvestitureHud.cs` | OnGUI-шкала: тёплый fill + белый столбик `Absorbed` |
| `Assets\Alan_Fury\Player\WitchLight.cs` | Старый «ведьмин огонёк» на **E** (мана). В префабе/сценах **не висит**. Комментарий в InvestitureLight: «Переименовываем бывший WitchLight» |
| `Assets\Alan_Fury\Map\LocalLightNature.cs` | Круг света на unlit-природе; висит на корневом Light игрока |
| `Assets\Alan_Fury\Humanoid\HumanoidLocomotion.cs` | Берёт `InvestitureLight` (скорость, телепорт, ульта в аниматоре). Свечением не управляет. В префабе поле `investiture: {fileID: 0}`, в коде ищется `GetComponentInChildren` (~стр. 563) |
| `Assets\Alan_Fury\Player\PlayerMovement3D.cs` | Телепорт тратит белый через `TrySpendForTeleport` (~68–70). Свечением не управляет |
| `Assets\Alan_Fury\Player\Magic\LightPillar.cs` | VFX столба заклинания, не свечение персонажа |

`HasLightTail` объявлен в `InvestitureLight` (стр. 173: `AbsorbLevel >= 3 || IsUltActive`), **нигде больше не используется** — хвоста/шлейфа в коде нет.

Ввода через Input System / action map на R нет: только старый `Input.GetKey(absorbKey)`, дефолт и в префабе `KeyCode.R` (YAML `absorbKey: 114`).

ParticleSystem на `Player.prefab` нет.

---

## 2. Где включается визуальное свечение

### 2.1. Код InvestitureLight — единственное программное управление свечением персонажа

`Awake` (72–79): если `faceRenderer` пуст, берётся `GetComponentInChildren<Renderer>()` (первый попавшийся; в префабе ссылка задана). Затем `SetupFace` и, если `usePointLight`, `CreateLight`.

`SetupFace` (191–197):

```csharp
_faceMat = faceRenderer.material;          // инстанс только слота 0
_faceMat.EnableKeyword("_EMISSION");       // для ProPixelizer это невалидный keyword
_faceMat.SetColor(EmissionId, Color.black);
```

`CreateLight` (199–209): в рантайме создаётся дочерний объект `"InvestitureLight"`, Point Light, цвет `lightColor` (1, 0.9, 0.6), range `lightRange` (8), **`intensity = 0`**. Этот свет не тот, что уже лежит в префабе.

Каждый кадр `Update` в конце зовёт `UpdateVisual` (211–226):

```csharp
float t = Mathf.Clamp01(currentFill / levels);
float faceK = CurrentLevel > 0 ? Mathf.Lerp(0.25f, 1f, t) : 0f;
if (Absorbed > 0.01f)
    faceK = Mathf.Max(faceK, 0.6f + AbsorbLevel * 0.05f);

if (_faceMat != null)
    _faceMat.SetColor(EmissionId, faceEmission * (maxFaceIntensity * faceK));

if (_light != null)
{
    _light.intensity = faceK * 1.4f;
    _light.enabled = faceK > 0.01f;
}
```

Стартовые значения полей (и те же в YAML префаба, строки 1262–1280):

- `currentFill = 0`
- `fillPerSecond = 0.08`
- `levels = 7`, `overflowMax = 2`
- `absorbKey = KeyCode.R`, `absorbRate = 1.2`
- `faceRenderer` → SkinnedMeshRenderer `AKER_HELM` (stripped fileID `3060140897778545479` ← источник `2895560727088546840` в `AKER_PREFAB`)
- `faceEmission = (1, 0.92, 0.7)`, `maxFaceIntensity = 3.5`
- `usePointLight = 1`, `lightColor = (1, 0.9, 0.6)`, `lightRange = 8`

В `Awake` интенсивность runtime-света 0, emission инстанса шлема — чёрный. Постоянное ненулевое свечение из этого скрипта в момент старта нет; оно появляется, как только `CurrentLevel > 0`.

### 2.2. Постоянные Light в Player.prefab (не из кода)

**A. Дочерний `Point Light`** (`GameObject` стр. 3–20, Light `&8221927781556535376`, стр. 36–97):

- `m_IsActive: 1`, `m_Enabled: 1`
- `m_Type: 2` (Point), цвет тёплый `(0.925, 0.877, 0.807)`
- **`m_Intensity: 80`**, **`m_Range: 250`**
- Локальная позиция `(0, 10, 0)`
- Есть `UniversalAdditionalLightData`

Это по сути «личное солнце» над персонажем, всегда включено.

**B. Point Light на корне `Player`** (`&513820049935331392`, стр. 1147–1208):

- `m_Enabled: 1`, тип Point, цвет белый
- **`m_Intensity: 1`**, **`m_Range: 10`**
- Рядом `LocalLightNature` (`&3702021059671560228`, стр. 1209–1226): `affectNature: 1`, `natureStrength: 1.4`, `falloff: 1.6`, `useLightColor: 1` — подсвечивает кроны/траву в радиусе этого света, тоже всегда.

Итого в рантайме может быть **три** точечных источника: A и B из префаба (всегда) + C, созданный `CreateLight` (растёт вместе со шкалой).

### 2.3. Материалы / шейдер / emission

Вложенный персонаж: `Assets\Alan_Fury\Player\Prefab\old\AKER_PREFAB.prefab` (guid `644f99b0…`). Меш шлема из `Assets\Alan_Fury\Player\Avatar\AKER_T.fbx`.

Материалы AKER — шейдер **`ProPixelizer/SRP/PixelizedWithOutline`** (`Assets\ProPixelizer\SRP\PixelizedWithOutline.shader`, guid `71d6765ad72e11541bc1448c891bbcf9`). Emission в графе `ProPixelizerBase.shadergraph` идёт в `SurfaceDescription.Emission` **без** keyword-переключателя. Цвет множится на текстуру `_Emission`. GUI пишет, что дефолтные цвет и текстура — чёрные; в Properties обёртки у `_Emission` дефолт `"white"`. На материалах карта `_Emission` / `_EmissionMap` не назначена (`fileID: 0`). `_EmissiveVertexColorWeight: 0`.

`InvestitureLight` делает `EnableKeyword("_EMISSION")`, но в YAML материалов `_EMISSION` стоит в **`m_InvalidKeywords`**. У ProPixelizer в ShaderGUI фигурирует другое слово (`USE_EMISSION_ON`), и в самом шейдере/графе его нет. Смена `_EmissionColor` из кода может сработать (свойство есть), keyword — нет.

Оверрайды в `Player.prefab` с **ненулевым** emission:

| Меш | Слот | Материал | `_EmissionColor` |
|---|---|---|---|
| `AKER_HELM` (это `faceRenderer`) | 0 | `AKER1 6.mat` | `(1, 0.828, 0, 0)` + keyword `_EMISSION` (invalid) |
| `AKER_HELM` | 1 | `AKER1 8.mat` | `(0,0,0)` — кодом не трогается |
| `AKER_BASA_HEAD` | 0, 1 | `AKER1 6.mat` | то же золото, **код не управляет** |
| `AKER_BASA_HEAD` | 2 | `AKER1 13.mat` | `(0.844, 0.988, 1, 0)` голубой, **код не управляет** |
| `AKER SWORD` | 0, 2 | `AKER1 6.mat` | золото, **код не управляет** |
| `AKER_SHIELD` | 0 | `AKER1 6.mat` | золото, **код не управляет** |

`faceRenderer.material` создаёт инстанс только слота 0 шлема и в `Awake` красит его в чёрный. Общий `AKER1 6.mat` на голове/мече/щите от этого не обнуляется.

Файлы: `Assets\Alan_Fury\Materials\AKER\AKER1 6.mat`, `AKER1 13.mat` (также 14 и 15 с emission, но на игроке в оверрайдах не стоят).

### 2.4. Постпроцесс и частицы

`SampleScene`: камера `m_RenderPostProcessing: 1`, Global Volume → `Assets\Settings\SampleSceneProfile.asset`.  
**Bloom `active: 0`** (хотя в профиле прописаны threshold 1, intensity 15, scatter 0.7). Vignette и Tonemapping тоже `active: 0`. Bloom сейчас не усиливает свечение.

Particle systems на игроке нет.

---

## 3. Текущая логика шкалы и света

### Накопление «жёлтого» света (само)

Пока `!IsAbsorbing`, каждый кадр (81–88):

```csharp
currentFill = Mathf.Min(levels + overflowMax, currentFill + fillPerSecond * Time.deltaTime);
```

С 0 до 1 уровня ≈ 12.5 с, до 7 ≈ 87.5 с, ещё overflow до 9. Ввод не нужен.

### Впитывание (R, белый слой)

`wantAbsorb = Input.GetKey(KeyCode.R)`. Если шкалы > 0.01 и нет ульты: `IsAbsorbing = true`, из `currentFill` в `Absorbed` уходит `absorbRate * dt` (1.2/с). Запоминается пик `CurrentLevel`. По отпусканию R: `AbsorbLevel = max(AbsorbLevel, peak)`; если уровень ≥ 5 и шкалы почти не осталось — ульта.

HUD (`InvestitureHud`, 59–64, 77–84): белый столбик слева только при `Absorbed > 0.01`; подписи «впитываю» / «белый X урY» / «ульта». Это UI, не меш.

### Ульта и траты

Ульта: `Absorbed` горит по `1 пункт / ultSecondsPerLevel` (7 с); действия бесплатны. `EndUlt` обнуляет `Absorbed` и `AbsorbLevel`. Вне ульты белый тратят телепорт (0.5), удар (0.35), блок с 4 уровня (0.4), лечение (0.6), смертельный удар (1). Если `Absorbed ≤ 0.01`, `AbsorbLevel = 0`.

`IsEmpowered => Absorbed > 0.01`. Скорость ходьбы (`SpeedMultiplier`) считается от **`CurrentLevel` шкалы**, не от белого.

### Когда гаснет программный визуал

`faceK = 0` только если `CurrentLevel == 0` **и** `Absorbed ≤ 0.01`.  
Как только шкала сама дошла до 1, `faceK ≥ Lerp(0.25, 1, t)` и **сам не гаснет**, пока шкалу не опустошить впитыванием почти до нуля (и не израсходовать белый). Обычный расход белого шкалу не обнуляет — жёлтый fill продолжает расти, свечение остаётся.

Оценка яркости (если emission виден): при уровне 1 и fill≈1, `t≈1/7`, `faceK≈0.36`, цвет ≈ `faceEmission * 3.5 * 0.36`. На полной шкале `faceK = 1`, множитель 3.5. Runtime light: `intensity = faceK * 1.4` (до 1.4).

Базового `min intensity > 0` в коде нет. База — префабные Light (80 и 1) и, возможно, запечённый emission на голове/мече/щите.

---

## 4. Связанные файлы

- `Assets\Alan_Fury\Player\Magic\InvestitureLight.cs`
- `Assets\Alan_Fury\Player\Magic\InvestitureHud.cs`
- `Assets\Alan_Fury\Player\WitchLight.cs` (не прикреплён)
- `Assets\Alan_Fury\Map\LocalLightNature.cs`
- `Assets\Alan_Fury\Player\Prefab\Player.prefab` + `.meta` (guid `4f15a7177df3aeb47968e1a129db1000`)
- `Assets\Alan_Fury\Player\Prefab\old\AKER_PREFAB.prefab`
- `Assets\Alan_Fury\Player\Avatar\AKER_T.fbx`
- `Assets\Alan_Fury\Materials\AKER\AKER1 6.mat`, `AKER1 13.mat` и остальные AKER1*.mat
- `Assets\ProPixelizer\SRP\PixelizedWithOutline.shader`
- `Assets\ProPixelizer\ShaderGraph\ProPixelizerBase.shadergraph`
- Сцены: `Assets\Alan_Fury\Scenes\SampleScene.unity` (в билде), `DEMKA.unity` — оверрайдов Investiture/Player Light нет
- `Assets\Settings\SampleSceneProfile.asset` — Bloom выключен
- `ProjectSettings\EditorBuildSettings.asset` — SampleScene, DEMKA, RegionMap

---

## 5. Комментарии и дефолты, из-за которых свечение может быть всегда включено

- Шапка `InvestitureLight` (стр. 3–12): «R удерживать — впитывать свет из шкалы в персонажа (белый слой)». Про то, что **меш/точечный свет следуют за жёлтой шкалой, а не за белым**, не сказано. Расхождение как раз здесь.
- Комментарий «Переименовываем бывший WitchLight»: старый скрипт светил только после E. Новый светит от автонакопления шкалы.
- `usePointLight = true` по умолчанию — второй динамический свет поверх двух префабных.
- `fillPerSecond = 0.08` и авторост при `!IsAbsorbing` — шкала (и визуал) сами выходят на ненулевой уровень.
- `CurrentLevel > 0 ? Lerp(0.25, 1, t) : 0` — после первого уровня минимальная яркость уже 25%, не с нуля.
- Префабные Light включены (`m_Enabled: 1`), у верхнего intensity 80 / range 250.
- В SampleScene Directional Light выключен — персональные лампы игрока становятся основным освещением.
- `AKER1 6` / `AKER1 13`: `_EMISSION` + ненулевой `_EmissionColor` на голове, мече, щите вне контроля скрипта.

---

## Что проверяли и не нашли

- `WitchLight` в префабе/сценах (guid `85219835…`) — не используется.
- Input Actions на R.
- ParticleSystem / playOnAwake на игроке.
- Активный Bloom (в профиле выключен).
- Использование `HasLightTail`.
- Оверрайды Investiture в SampleScene/DEMKA.
- Поля `minIntensity` / постоянного ненулевого `faceK` при `currentFill = 0`.

Ничего не удалялось и не правилось. Если позже чинить: в `UpdateVisual` считать `faceK` только от `Absorbed` (и/или `IsAbsorbing`), и отдельно решить судьбу двух всегда включённых Light на префабе.

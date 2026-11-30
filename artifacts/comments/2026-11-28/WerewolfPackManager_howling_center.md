# WerewolfPackManager.cs — центр Воющей пущи (2026-11-28 19:4x MSK)

Файл: Assets/Alan_Fury/VRAGI/Fury/Pack/WerewolfPackManager.cs (+5 строк). Копия: artifacts/буфер/WerewolfPackManager.cs

Проблема: патруль и логово стояли не вокруг пущи. HowlingCenterSmall считал центр по решётке 1/7 (2q-r, q+3r) -> для (2,-1) выходило (5,-1). Центр в мире = большой гекс × SuperScale (=3) -> (6,-3).

Изменения:
1. HowlingCenterSmall: q = hq * RegionLayout.SuperScale; r = hr * RegionLayout.SuperScale. Fallback на RegionHexMap.HowlingQ/R при RegionLayout.Howling == (0,0) сохранён.
2. PlaceDenInHowling: центр берётся из HowlingCenterSmall -> stream.HexToWorld (свой расчёт q/r убран).
3. DenPoint (den == null): stream.HexToWorld(HowlingCenterSmall) вместо HowlingQ/R.
4. HunterPoint: HowlingCenterSmall + _dq[i]*2 / _dr[i]*2.
5. TerritoryPoint: HexCenter(HowlingCenterSmall).
OuterHexCenter (кольцо патруля) уже использовал HowlingCenterSmall — исправляется автоматически.

Не проверено в Unity (компиляция/игра).
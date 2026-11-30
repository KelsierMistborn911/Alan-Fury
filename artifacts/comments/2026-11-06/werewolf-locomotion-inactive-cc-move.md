# WerewolfLocomotion: skip CharacterController.Move when abstract / disabled

**Date:** 2026-11-06 (Europe/Moscow)
**File:** `Assets/Alan_Fury/VRAGI/Fury/WerewolfLocomotion.cs`

## Problem
`LateUpdate`, `TickVault`, and `TickClingHold` called `_cc.Move(...)` even when the wolf was abstract (`WolfDuty.live == false`) or the CharacterController was disabled. That matches the Unity spam: Move on an inactive controller. `WolfDuty` / `TryPlaceOnGround` already disable the CC for distant wolves; locomotion did not check.

## Fix
Before every `_cc.Move` path:
- if `WolfDuty` is present and `!duty.live` → return
- if `_cc == null` or `!_cc.enabled` → return

Live-wolf movement logic is unchanged.

## Buffer
Fixed script: `artifacts/буфер/WerewolfLocomotion.cs`

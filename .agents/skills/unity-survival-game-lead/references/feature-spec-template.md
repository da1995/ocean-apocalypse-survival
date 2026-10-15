# Gameplay Feature Specification

## Goal and non-goals
- Player-visible result:
- Why the feature exists:
- Explicitly out of scope:

## Input and trigger
- PC keyboard/mouse:
- Android touch:
- System/event trigger:
- Cancel/interruption:

## Preconditions
- Range/tool/resources/target state/cooldown/biome/time:

## State machine
| Current state | Input/event | Preconditions | Next state | Side effects |
|---|---|---|---|---|
| | | | | |

## Rules and values
- Formula and units:
- Timing/cooldown:
- Random behavior/seed:
- Capacity/limits:
- Failure rules:

## State ownership
- Authoritative data owner:
- Allowed writers:
- Readers:
- Events/commands:

## Feedback and side effects
- UI:
- Animation/VFX/SFX:
- Inventory/resources:
- World state:
- Save fields:

## Edge cases
- Full inventory or missing materials:
- Target destroyed/out of range:
- Player interruption/death/pause:
- During save/load:
- Rapid repeated input:
- Simultaneous events:
- Missing/invalid configuration:

## Acceptance criteria
Write observable statements, not “works correctly”.
- [ ] Example: crafting a recipe costing 2 wood from 3 wood leaves exactly 1 wood.
- [ ] Example: if materials are insufficient, no output is created and no resource is consumed.
- [ ] Example: after save/load, inventory contents match the saved state.

## Tests
- Unit tests:
- Edit Mode:
- Play Mode:
- Manual steps:
- PC/Android differences:

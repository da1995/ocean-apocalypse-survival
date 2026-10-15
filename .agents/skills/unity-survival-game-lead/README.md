# Unity Survival Game Lead — Custom Agent Skill

A project-level lead skill for Unity 2D/2.5D survival, gathering, crafting and base building. It coordinates direction, gameplay specs, architecture, world design, economy, implementation and QA.

## Problems it targets
- AI guesses unstated rules and implements the wrong behavior.
- Multiple components own copies of the same state.
- Fixes address symptoms and the same bug returns.
- Features are declared complete without meaningful acceptance tests.
- Balance changes ignore their downstream effects.
- Large batches of code become difficult to verify.

## Files
- `SKILL.md`: master workflow.
- `references/feature-spec-template.md`: feature spec and acceptance criteria.
- `references/bug-investigation-template.md`: root cause and failed attempts record.
- `references/architecture-decision-template.md`: architecture decision record.
- `references/economy-balance-template.md`: resource flow and balance sheet.
- `references/companion-skills.md`: existing public skills.

## Install
For Codex and many Agent Skills-compatible tools, copy this folder to:
`.agents/skills/unity-survival-game-lead/`

For Claude Code, use:
`.claude/skills/unity-survival-game-lead/`

At the start of a development task, tell the agent:
> Follow `unity-survival-game-lead` first. Inspect project instructions and related code; define acceptance criteria and change impact; implement the smallest testable slice; use root-cause debugging instead of speculative patches; run available tests and report evidence and anything not verified.

## Limitation
A Skill can enforce a better workflow, but cannot replace running Unity, device testing, or automated tests. If the agent cannot run the Editor/Player, it must disclose what remains unverified.

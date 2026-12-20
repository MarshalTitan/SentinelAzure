# Azure 0.1.0.2 functionality and acceptance

The Windows release workflow runs the offline checks on the packaged commit. No row has a live gameplay pass yet. A simulated cast, a loaded sheet or a rendered window cannot establish that the game accepted an action. Record the build, result and conditions for each supervised test before changing its status.

| Area | Implementation and automated coverage | Live acceptance |
| --- | --- | --- |
| Dashboard and journals | Read game sheets, spell unlocks, equipment, levels and quests. Separate character keys and reload tests. | Pending. Switch jobs and characters. Confirm no other character's queue starts. |
| Spellbook | 124 indexed spells and 488 distinct source records. Search, type filters, pins and alternatives. Unknown future entries use hints. | Pending. Compare with Blue Magic Spellbook and check a source with alternate enemies. |
| Ranking and routing | Ten default tiers with eligibility and cost adjustments. Tests cover preferences, unlocks, party gates, travel, same-location grouping, failed sources and cooldowns. | Pending. Pin an alternate camp, set one attempt, then test with and without fallback. |
| Field hunting | 92 candidate records across 36 spells. Route ownership, fresh effect checks, pull restrictions, HP thresholds, healing and learning confirmation. | Pending. First use a low-level opponent with a clear cast. Check that interruption never permits a finisher. Verify success in the game spellbook. |
| Travel | vnavmesh route checks, Lifestream fare cap, mount attempt, flight flag and timeout handling. | Pending. Test on foot, in flight, denied teleport, unavailable mesh, unreachable terrain and another active route. |
| Special encounters | Conditional rules for Drill Cannons, Eerie Soundwave, enemy HP thresholds, and wounded enemies. FATEs, treasure, event and unsupported conditional sources have guidance. | Pending for supported cases. Automated general mechanics, weather and event spawning unavailable. |
| Loadouts | Ten modes, exact slot journal, prerequisites, shared cooldowns, ranks, damage restrictions and manual edit checks. | Pending. Test empty slots, pending recasts, failed changes, pause, manual edits and reload recovery. |
| Carnivale | 32 strategies and 60 acts, six feat sets, stage rules, automatic prerequisite hunts and set preparation. | Pending. Test guided stages 1, 10, 20 and 32, a failed attempt and an unrelated clear. Confirm manual entry and combat for guided runs. |
| Stage 11 | Travel, exact attendant, localized entry checks, stage identity, combat selection, movement and two simulated waves, guarded results and queue transitions. | Pending. Verify the actual UI, targets, damage and results using the supervised steps below. |
| Weekly and achievements | Read the native briefing and award flags. Restriction tests distinguish missing, incompatible and available sets. | Pending. Reopen briefing after a normal clear without the bonus and verify no credit. Check the reset boundary and missing achievement data. |
| Job quests | Quest order and spell requirements from game sheets. Single-quest Questionable dispatch with progress and ownership checks. | Pending. Test unavailable path, another active quest, handoff, timeout and actual completion. |
| Totems | Match 13 item unlocks and eligible free offers. Verify bag receipt and spell unlock separately. | Pending. Verify seller, actual shop type, sorting, disabled row, full bag, manual confirmation and owned item. No automatic NPC opening or confirmation. |
| Duties and Blue Mage Log | Routes, prerequisites, access, party guidance and spellbook monitoring. Ordinary clears never grant Log credit. | Manual. Duty registration, party formation, fight execution and qualifying Log flags are unsupported. |
| Leveling and Complete Blue Mage | Hunt missing nearby-level spells. Configurable goal order, stage preparation, guided stops and saved queue. | Pending. Verify progress after a level and a partial run. Repeat experience grinding is unsupported. |
| Core, Hub and Profiles | Pinned Core binaries, Summary and OpenSettings, Profiles metadata and Hub readiness checks. | Pending. Check Hub launch, repair pause, recovery, profile change and reload. |
| Goals and Reset | Character-bound progress channel. Goals reads membership only. Reset reads opted-in weekly flags. Contract and stale observation tests. | Pending. Change characters, disable Azure and open Achievements and the briefing. Check unknown flags and reset rollover. |
| Inventory, Rewind and Scheduler | Last observed storage locations, user-triggered local capture, optional session timer and reservation checks. | Pending. Confirm remote stock cannot be consumed, no automatic export occurs, and scheduling skips a busy window. External scheduled duty fights and Duo coordination unavailable. |
| Recovery and UI | Recovery journal, bounded timeouts and pause, resume, stop. Native ImGui checks for all pages, themes, scales and minimized mode. | Pending. Check keyboard commands, tracker, death and manual revival, logout while paused, lost provider and stuck movement. |

## Supervised Stage 11 check

1. With 1–10 and 25 cleared, choose **Complete Blue Mage** with Stage 11 next. Verify the queue shows 11, equips a usable set and honors the fare limit. Repeat from the Steps of Thal with teleports disabled.
2. Check the correct attendant, stage title, Challenge button and matching invitation. An existing unrelated invitation or confirmation must stay untouched. Pause and check owned movement stops.
3. Enter Stage 11 manually and resume. Verify no action slots change. Check two gas bombs in Act 1 and four in Act 2. Repeat without Hydro Pull using Sticky Tongue and Sonic Boom. Watch for real casts, changing targets, HP loss and Fulmination resets.
4. A wave transition must keep the stage active. Another Carnivale stage must never trigger combat or an exit. Defeat or early departure must never count as progress.
5. Verify one exit after the result, a fresh clear outside, one completed step, and replanning or restoration. Repeat with Stage 11 automation disabled and verify that the fight stays manual.

## Controlled first hunt

1. Choose one nearby missing field spell marked Auto, with no companion or competing controller. Start on foot. Disable paid travel for this check.
2. Confirm the correct enemy is selected. Observe the pull, the enemy's completed ability, the player's first finishing action and the spellbook verification in that order.
3. Pause while moving. Verify Azure stops its route and leaves unrelated navigation untouched. Resume and compare the live learned flag with History.
4. Stop the run. Verify the original spell slots return or a recovery warning explains the pending change. Repeat with an intentionally edited slot and confirm the manual edit survives.
5. For a failed learn, test a one-attempt limit. Check the next eligible source, the next spell in the region and a manual pin with alternatives off. Never infer a learned spell from a kill alone.

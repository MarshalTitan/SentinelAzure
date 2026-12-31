# Azure 0.3.0.0 functionality and acceptance

The Windows release workflow runs offline checks on the packaged commit. Live acceptance of this version is pending. A tester reached the Stage 11 results screen on an earlier build and reported that Azure stalled there. A simulated cast, a loaded sheet or a rendered window cannot establish that the game accepted an action. Record the build, conditions, completed acts and result for each supervised test before changing its status.

| Area | Implementation and automated coverage | Live acceptance |
| --- | --- | --- |
| Dashboard and journals | Read game sheets, spell unlocks, equipment, levels and quests. Separate character keys and reload tests. | Pending. Switch jobs and characters. Confirm no other character's queue starts. |
| Spellbook | 124 indexed spells and 507 distinct source records. Search, type filters, pins and alternatives. Unknown future entries use hints. | Pending. Compare with Blue Magic Spellbook and check a source with alternate enemies. |
| Ranking and routing | Ten default tiers with eligibility and cost adjustments. Tests cover preferences, unlocks, party gates, travel, same-location grouping, failed sources and cooldowns. | Pending. Pin an alternate camp, set one attempt, then test with and without fallback. |
| Field hunting | 101 regular and 11 conditional records, plus 61 opportunistic field records. Route ownership, pull restrictions, range changes, fresh effects, HP thresholds, healing and learning confirmation. | Pending. Check ranged and melee triggers, interruption and a contested pull. Verify the unlock in the game spellbook. |
| Travel | MappingTheRealm route checks, Lifestream fare cap, mount attempt, flight flag and timeout handling. | Pending. Test on foot, in flight, denied teleport, unavailable mesh, unreachable terrain and another active route. |
| Special encounters | HP and status triggers, Frog Legs routing through Idyllshire, and the paired Wamoura encounter for Exuviation. | Pending. Test each gate to the Hinterlands and an unavailable Wamoura ally. Check Exuviation resolves before the ally is killed. Weather, FATE and special spawn setup remain manual. |
| Loadouts | Ten modes, exact slot journal, prerequisites, shared cooldowns, ranks, damage restrictions and manual edit checks. | Pending. Test empty slots, pending recasts, failed changes, pause, manual edits and reload recovery. |
| Carnivale queue | All 32 stages, starting number, wraparound, selection, missing spells, level and access checks, saved reasons and prior opt-out migration. | Pending. Exercise each start button and change a prerequisite during a pause. Verify the newly ready stage returns. |
| Ordinary stage combat | Combat decisions for 60 acts, per-stage sets, exact duty and enemy checks, movement, interrupts, damage choices, defenses and act transitions. | Pending. Record each act and final result separately. Spot-check puzzle targets, reflection, burst and restricted movement using the sequence below. |
| Stage 11 and exit | Two bomb waves, Fulmination timers, localized Exit control, lingering combat flag, duplicate dispatch prevention and clear checks outside. | Pending. Reproduce the results stall below. Check the visible button, the single exit request and continuation to another stage. |
| Carnivale spell farming | 15 indexed routes for 12 spells. Tests cover holding attacks, preserving a teaching cast, allowing healing and limiting waits. | Pending. Repeat a previously cleared stage. Verify the old checkmark cannot end the run and a clear without the spell unlock counts as an attempt. |
| Weekly and achievements | Read the native briefing and award flags. Restriction tests distinguish missing, incompatible and available sets. | Pending. Reopen briefing after a normal clear without the bonus and verify no credit. Check the reset boundary and missing achievement data. |
| Job quests | Game quest order, external prerequisites, saved gearset selection, starter checks, level requirements, spell and stage gates, single-quest Questionable dispatch. | Pending. Test an unavailable path, another active quest, new unlock, missing gear, blocked story and a gate cleared during a run. Verify handoff and completion. |
| Totems | Match 13 item unlocks and eligible free offers. Verify bag receipt and spell unlock separately. | Pending. Verify seller, actual shop type, sorting, disabled row, full bag, manual confirmation and owned item. No automatic NPC opening or confirmation. |
| Solo dungeon spells | Exact invitation, travel ownership, teacher protection, per-source retries and spellbook confirmation | Pending live checks below. |
| Other duties and Blue Mage Log | Routes, prerequisites, party guidance and spellbook monitoring. | Manual. Form parties and fight other encounters yourself. Verify qualifying credit in the native Log. |
| Leveling and Complete Blue Mage | Solo field camps, level and claim checks, experience changes, quest progress, consecutive stage runs and saved goal priority. | Pending. Check gained experience after each kill, a level change, empty camp, competing player, job quest and the cap. Verify goal order returns after stage work. |
| Core, Hub and Profiles | Pinned Core binaries, Summary and OpenSettings, Profiles metadata and Hub readiness checks. | Pending. Check Hub launch, repair pause, recovery, profile change and reload. |
| Goals and Reset | Character-bound progress channel. Goals reads membership only. Reset reads opted-in weekly flags. Contract and stale observation tests. | Pending. Change characters, disable Azure and open Achievements and the briefing. Check unknown flags and reset rollover. |
| Inventory, Rewind and Scheduler | Last observed storage locations, user-triggered local capture, optional session timer and reservation checks. | Pending. Confirm remote stock cannot be consumed, no automatic export occurs, and scheduling skips a busy window. External scheduled duty fights and Duo coordination unavailable. |
| Recovery and UI | Recovery journal, bounded timeouts, pause, resume and stop. Native ImGui checks for all pages, themes, scales, minimized mode and 32 first-uncleared stage previews. | Pending. Check actual button clicks, keyboard commands, tracker, death and manual revival, logout while paused, lost provider and stuck movement. |

## Supervised Carnivale queue

1. Start solo on Blue Mage in the Steps of Thal with MappingTheRealm ready and competing controllers off. Enable preparation and automation in Settings. Select a number and check the guide opens without starting a run. Check the settings retained an earlier explicit opt-out on an upgraded character.
2. Press **Queue uncleared**. Check the lowest ready stage starts. Compare **Deferred stages** against one locked stage, one missing spell and one incompatible stage setting. Use **Pause**, fix one requirement and **Resume**. Verify the deferred reason clears when the stage becomes eligible.
3. Start a fresh queue with **Run from stage 11**. Verify ready stages 11 and higher are attempted before earlier gaps. Use **Clear selection**, **Add to selection** and **Queue selected** to restrict a separate run to two stages. A new queue replaces the paused one.
4. Observe every act of stages 1–32. Check element selection in 2, gaze in 6, slime placement and cover in 7, movement under Heavy in 14, reflection in 25, clone targeting in 30, Mimic in 31 and shields in 32. Watch for attacks during required holds. Check that optional burst yields to interrupts and that Loom under Heavy or Bind uses a reachable safe destination.
5. Disable automatic stage entry and combat, retain preparation, then try **Prep stage N**. Verify manual registration, combat and exit. Repeat with a weekly or achievement objective while ordinary automation is on. Verify a standard clear cannot award the bonus.

## Supervised Stage 11 check

1. With 1–10 and 25 cleared, choose **Complete Blue Mage** with Stage 11 next. Verify the queue shows 11, equips a usable set and honors the fare limit. Repeat from the Steps of Thal with teleports disabled.
2. Check the correct attendant, stage title, Challenge button and matching invitation. An existing unrelated invitation or confirmation must stay untouched. Pause and check owned movement stops.
3. Enter Stage 11 manually and resume. Verify no action slots change. Check two gas bombs in Act 1 and four in Act 2. Repeat without Hydro Pull using Sticky Tongue and Sonic Boom. Watch for real casts, changing targets, HP loss and Fulmination resets.
4. A wave transition must keep the stage active. Another Carnivale stage must never trigger combat or an exit. Verify that defeat returns to the same uncleared stage after revival. Check delayed clear flags, a wipe during a transition, an unexpected destination and Stop during recovery. Only a verified clear can advance a stage objective.
5. Recheck the reported stall with **Exit** visible while the combat flag remains set. The original result showed 3:06 and 118,200 points. Other valid times and scores must work. Check that unrelated dialogs or an incomplete result block dispatch. After one exit, verify a fresh clear outside, one completed step and the next ready stage or restoration.
6. If the verified Exit is unavailable, check that a timeout names the blocker and prompts for manual departure. A failed exit must never loop or dismiss an unrelated dialog.

## Stage 12 and solo sets

1. Start outside the arena. Confirm the set contains an available counter, stun and ranged attack. Enter Stage 12 facing away. Verify the shield, ranged pull, counter damage and Act 2 engagement. Check Spore Sac, Wild Horn, Trounce and Inflammable Fumes. Confirm timed spells wait for a stationary character and a new cone can preempt a cast. Check that clearing the cone does not send the player immediately back into it. Repeat with a blocked target and check that movement persists until a clear shot or a specific pause.
2. Check interrupt and hazard priority during an approach. Verify a confirmed clear, exit and next eligible stage. Compare outdoor and duty loadouts to learned spells, any stage overrides and the 24-slot limit.

## Automatic dungeon route

1. Enable MappingTheRealm, AutoDuty, standard BossMod and vnavmesh with other AI and rotations off. Select one supported source outside a duty. Verify missing paths, unsupported commands, an existing queue, mismatched invitations, groups and unexpected sync settings never start the route.
2. Check pre-entry set, exact invitation, one traversal and ordinary enemy pulls. At the teacher, check AutoDuty stops before the first non-damaging pull. An interrupted cast and another actor using the same action must never authorize the finisher. Check adds, range, facing, movement and auto-attack suppression.
3. Confirm normal departure after verified defeat and two fresh spellbook reads on return. Try a failed learn and then a successful learn. Wipe and check revival, departure and a new registration. Confirm a different dialog is never accepted. Test a clear without a spell and enough failed attempts to cross the usual cap. Turn repeat off and verify the attempt cap. Check the source pin and alternative setting, original Duty Finder options, and restoration of the original spells. Pause during registration and traversal, and verify no unrelated route is stopped.
4. Test an unavailable AutoDuty route separately with the guided fallback below.

## Supervised dungeon assistance

1. Enable **Allow Dungeon Farming**, equip Water Cannon and select the missing spell or its job quest. Verify a disabled dungeon preference, an incompatible source pin or an unrelated duty prevents boss automation.
2. Enter the Tam-Tara Deepcroft for #41 or the Aurum Vale for #10 solo and unrestricted, with level sync off. Navigate and clear the route manually. Check that a synced run, Explorer Mode and a party receive no assistance.
3. Move within 22 yalms of Galvanth or Coincounter with no unrelated enemies engaged. Watch Galvanth's adds and HP. If prompted, lower his HP gently. Confirm Azure waits for Mind Blast or Glower to resolve before finishing the boss.
4. Check the spellbook, leave manually and verify replanning. Repeat after a failed learn or a disengage. Neither a kill nor leaving the duty may grant credit.

## Controlled first hunt

1. Choose one nearby missing field spell marked Auto, with no companion or competing controller. Start on foot. Disable paid travel for this check.
2. Confirm the correct enemy is selected. Observe the pull, the enemy's completed ability, the player's first finishing action and the spellbook verification in that order.
3. Pause while moving. Verify Azure stops its route and leaves unrelated navigation untouched. Resume and compare the live learned flag with History.
4. Stop the run. Verify the original spell slots return or a recovery warning explains the pending change. Repeat with an intentionally edited slot and confirm the manual edit survives.
5. Disable repeat and test a one-attempt limit for a failed learn. Check the next eligible source, the next spell in the region and a manual pin with alternatives off. Never infer a learned spell from a kill alone.

## Solo Completion release checks

The Windows workflow exercises source identities, exclusions, ranking, progress reconciliation, per-character migration, retry limits, action evidence, duty and field handoffs, spell sets, Hub contracts and native ImGui surfaces. See [all 124 spell assessments](docs/Spell-Audit.md). Live tests below remain pending.

1. Start with only Water Cannon. Compare learned flags before and after a field lesson. Try Anzu, Master Coeurl, an open-world goblin and Apkallu. Confirm a second available spell is considered at a shared teacher. Cancel a cast, change targets and test a contested spawn.
2. Verify low HP triggers, melee and distance tactics, an instant effect and a paired heal. Confirm Azure defers ambiguous evidence and does not finish a protected teacher. Test a nearby active FATE, an expired one, a roaming mark and an enemy over the level cap.
3. Cross the old failed-roll limit. Compare attempts with native unlocks. Cause a route error, inspect cooldown and retry. Interrupt by logout, reload and character change. Confirm passive recovery of saved state, explicit Resume and unchanged manual slots.
4. Check a free shop offer, wrong vendor, full bag, a stale row, a confirmation, shop closure and a held item. Verify only a newly learned spell changes completion.
5. Try the 24 dungeon routes, four trial spells, two raid spells and 15 stage sources individually. Check sync options, early departure, shared objectives, navigation release, native flags, confirmed missed roll and re-entry. Reject a group join at each handoff.
6. Start the selected workflow in Hub and test stop, pause and resume. Let Hub service repairs. Test a field death with and without pending raise, provider loss, a 60-second stall, Rewind local diagnostics and a Scheduler conflict. Check no other workflow is stopped.

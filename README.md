# Sentinel Azure

## Solo Completion · 0.3.0.0

Equip Blue Mage, leave your party and open `/sazure solo`. Check the route and travel permissions, then choose **Complete All Solo Spells**. This starts a supervised queue. Azure plans from your current spellbook, follows eligible routes and pauses when the remaining spells need help. Use **Resume** to pick up the same character’s queue after a restart. **Stop** discards it.

The [individual spell report](docs/Spell-Audit.md) covers 124 spells and 507 recorded sources. **73** have at least one implemented lesson or reward path. **50** have guidance only. Water Cannon comes with the job. The 73 include shop rewards, nearby encounters and routes with equipment, level or unlock requirements. Live acceptance remains pending for all routes.

- Choose a shorter run by category or mark individual spells in **Spellbook**. Check the active teacher, next five stops, per-spell attempts and estimated time on **Solo Completion**. Counts overlap. Time excludes future failed rolls and guided steps.
- **Repeat Until Spell Learned** keeps trying after a verified lesson without an unlock. A cast start, kill, reward receipt or exit alone gives no credit. Check History for mechanical failures. Fix the cause and use **Retry Deferred Objectives**. Dungeons also respect the earlier repeat preference.
- **Automatic Death Recovery** can return a defeated solo field learner to its home point after a delay when no raise is pending. Switch it off before starting if you prefer to handle deaths. Azure can wait for Hub repairs when auto-repair is also enabled in Hub.
- Enable **Settings → Use Solo Completion for Hub Start** to make Hub’s workflow Start run this queue for the current character. The default remains **Complete Blue Mage**, which also handles leveling, quests and other goals. Hub can pause, resume or stop an active queue either way.
- **Claim Available Totems** checks the open free shop and your inventory. Open the correct shop, reveal eligible offers, handle confirmation and close the shop for item use. Unsupported duties, blocked unlocks and manual quest steps need your help. The solo queue never registers for a group.

## Navigation

Azure uses [MappingTheRealm](https://github.com/PunishXIV/MappingTheRealm) (MTR) 2.0+ for its own movement. If MTR is missing, open **Plugins**, choose **Copy Puni.sh repository**, add `https://love.puni.sh/ment.json` to Dalamud and install MTR. Installed copies show **Open Settings** instead. Follow any enable or update guidance in Dalamud. Test connections and check mesh status before starting. Azure uses native IPC, with no compatibility bridge required.

- Field and Celestium approaches use cancellable path queries, floor checks and live endpoint verification. Flight uses the local mesh and the character’s unlocks. Lifestream retains fare-capped teleports and the selected Aethernet connection.
- When a field approach stalls, Azure tries a ground detour and can mount and fly if travel settings and the location permit. The final approach to the Celestium attendant stays on foot. Verified gate crossings, combat positioning and duty routes keep their original path checks.
- Combat follows checked arena corners and short repositioning paths. Azure keeps teacher protection, casting safeguards and encounter-specific avoidance. Hub controls apply to the supervised workflow. Resuming rechecks conditions and the saved queue.
- Keep **vnavmesh** enabled separately for [AutoDuty 0.0.0.410](https://github.com/erdelf/AutoDuty/blob/0.0.0.410/AutoDuty/IPC/IPCSubscriber.cs), which checks that plugin by name. Azure verifies AutoDuty is idle or has paused traversal before moving. [Questionable v16.1.0.0](https://github.com/PunishXIV/Questionable/blob/v16.1.0.0/Questionable/Questionable.json) uses MTR and TextAdvance. Earlier releases can require vnavmesh and Lifestream.

## Performance review · 0.2.0.0

Use **Performance** or `/sazure review` for the latest 100 observed automated stage attempts. Personal bests compare time from first verified combat to last combat sample. Joining an existing stage does not count toward records. Movement, casting, intentional holds and idle are sampled, with long gaps excluded. Stage 11 uses a dedicated solver without tactical wait telemetry. Enemy casts are observed, not proof of a hit. Rejects count failed game action submissions. Rewind can supplement the review with observed actions and amounts when local recording is available. For optional Rewind readings, enable sharing of duty action rows and totals on its Recording page before combat. An unknown value means no reliable reading. Use **Report Issue** to preview a report locally.

Choose a spell number for a prerequisite tree, source and estimated acquisition time. Use the Spellbook for alternate sources and the Queue for activity presets. Equipment suggestions flag below-average armour or accessories. Check actual stats, job suitability and sync. The learner keeps up to 300 recent results. Hub can request playable lesson and stage suggestions. Recommendations never change a queue.

Sentinel Azure is a standalone Blue Mage progression plugin for Dalamud API 15. Install it from the [Sentinel repository](https://raw.githubusercontent.com/MarshalTitan/Sentinel/main/repo.json) and open `/sazure`. Supervise runs. The [testing matrix](TEST_MATRIX.md) lists the live checks still needed.

## First run

1. Open **Plugins** and test connections. Install **MappingTheRealm 2.0+** for automatic movement in the field and arena. Add **Lifestream** for teleports and **Questionable** for supported job quests. The spellbook and guides work independently.
2. Start outside duties and parties. Dismiss your companion, stop navigation and turn off auto-targeting and other combat rotations. Unload BossMod Reborn for field learning if exclusive control cannot be confirmed.
3. Check **Dashboard**. Turn on Lifestream travel and approve the gil limit **per trip** if you want paid teleports. Both start off. To feed Goals and Reset, enable local progress sharing. **Settings** lets you change the limit and retry allowance. The defaults are 1,000 gil per approved trip, five route failures per source, and no group content. The Queue page controls goal priority and spell-set recovery.
4. In **Spellbook**, search by spell, number, zone, enemy or ability. Open **Sources** for the recommended method, alternatives, requirements and estimated time. **Prefer** pins a source for this character. A pinned manual source takes precedence over an automatic route. Unpin it to restore normal ranking.
5. Try a single nearby **Auto** spell first. Supervise the pull and avoid hazards. Azure waits for the enemy's action response or effect before trying to finish the fight. Check the learned spell in game. Use **Spell Farming** for a selection, open-world objectives or all obtainable spells.
6. **Complete Blue Mage** follows the priorities on **Automation Queue**. When it reaches the Carnivale it continues through ready stages, checks for missing prerequisites and returns to the remaining goals. Watch the tracker and pause before giving another plugin control. A new queue replaces a paused one.

| Command | Action |
| --- | --- |
| `/sazure` | Open or toggle Azure |
| `/sazure solo` | Open Solo Completion without starting a run |
| `/sazure book`, `/sazure farm`, `/sazure queue`, `/sazure settings` | Open a page |
| `/sazure pause`, `/sazure resume` | Save the queue or continue from a fresh scan |
| `/sazure stop` | Stop Azure, cancel a pending scheduled start and discard its queue |

## How Azure chooses a source

The default order starts with Whalaqee totems, regular field enemies, conditional field enemies and FATEs. It then considers unsynced solo dungeons, trials and raids in that order, the Carnivale, eligible synced duties and group guidance. Level, equipment, travel, listed fares, unlocks, known spells and party size affect the result. Time, respawns, chance and solo difficulty are estimates. An available location can still require manual action.

The planner groups compatible spells in a region or duty, then orders field stops by map distance. Automatic runs select executable methods and replan after each result. A temporary failure defers that source for three minutes. Other work can continue during that interval. After the route failure cap, use **Reset limits and retry** on the paused queue to try again. With alternatives disabled, Azure stays with the initially attempted or pinned method. The same ranking is used for job quest gates, required stage spells and weekly or achievement prep.

With automatic field sets enabled, Azure can hunt missing prerequisite spells before returning to a selected target. For example, the Abalathian Wamoura route for **#73 Exuviation** needs Sticky Tongue and either Flying Sardine or Missile. Azure checks for a nearby ally the Wamoura can heal. If either prerequisite is unavailable or the pair cannot be found, check the tracker and source alternatives.

[Source data and exceptions](Data/SOURCES.md) covers 507 records for 124 spells. The live spellbook supplies names, icons, ranks and learned flags. A new unindexed spell receives a native location hint when possible and requires a reviewed route for automation.

## Masked Carnivale

Equip Blue Mage, unlock the Carnivale, leave your party and close the in-game briefing before starting. In **Settings**, enable **Prepare Masked Carnivale stages** and **Automate all 32 stages, including entry and combat**. Both default to on for new characters. An earlier Stage 11 opt-out carries forward. Leave competing movement, targeting and combat controls off. Azure handles registration and combat itself. AutoDuty and Questionable are unnecessary for stages.

On **Masked Carnivale**, selecting a number opens its strategy, spell requirements and **Stage settings**. Choose a start button when ready to play.

| Button | What starts immediately |
| --- | --- |
| **Queue uncleared** | All stages the game reports as incomplete, starting with the lowest ready number. **Queue uncleared stages** on Automation Queue does the same. |
| **Run from stage N** | All incomplete stages, starting at N and wrapping to earlier numbers. For example, start at 11 to try 11 first, then 12 onward, then earlier gaps. |
| **Queue selected** | Only the incomplete stages you marked with **Add to selection**. To try just Stage 11, clear the selection, add 11 and press **Queue selected (1)**. |

Azure defers locked stages, level requirements, missing spells and incompatible sets. See **Deferred stages** on Automation Queue for the reason. When no selected stage is ready, Azure looks for supported sources for missing spells. Check **Stage settings** for required or excluded spells and rank limits if a set cannot be built. Resolve manual prerequisites and press **Resume**.

Azure prepares one spell set for the entire stage, travels to the Celestium Attendant in Ul'dah, checks the localized stage title and accepts only a matching invitation. If paid travel is off, start in the Steps of Thal. To resume an uncleared stage you entered manually, use a queue that includes it and equip the required set before entering. Azure verifies the duty and keeps the current slots inside.

For **Stage 11**, bring Hydro Pull, Sonic Boom or Water Cannon, or pair Sticky Tongue with Alpine Draft or The Ram's Voice. Azure handles both bomb waves and tracks Fulmination. For other stages, the route can use optional burst spells and Loom under Heavy or Bind when the mechanic permits.

For **Stage 12**, Azure uses a counter shield and a ranged pull for the Roselets. Against Hydnora it looks for Wild Horn and Trounce cones, renews a counter for Spore Sac and saves a stun or mitigation for Inflammable Fumes. Time spent standing still can be deliberate while waiting for a volley, a safe path or a cast. Azure checks that movement has stopped before starting a timed cast. Known dangerous attacks take priority over routine damage. Stay ready to intervene for unrecognized attacks or pathfinding failures.

After a verified clear, Azure requests **Exit** once, including when the combat indicator lingers over the results. It checks for the clear outside before continuing. On defeat Azure waits for revival and a fresh stage check in Ul'dah, then retries the unfinished stage. An uncertain return or a stalled action can still pause the run. Follow the tracker, leave the completed duty manually if prompted, then resume. A previously accepted teleport or registration may finish after pausing. Spell farming can revisit a cleared stage for a missing spell. Only a spellbook unlock counts as a learn.

For encounter details see [Auric's guide](https://astralflamesblog.wordpress.com/aurics-guide-to-the-masked-carnivale/), [Grimm's guide](https://docs.google.com/document/d/1kSSa-ddcEZ1UEJIs8oIYq6FlFeqOjmo5rLNdTSADcMo/edit?tab=t.0) and the [stage-by-stage reference](docs/Integrations.md#masked-carnivale-coverage).

## Leveling and job quests

- On **Leveling**, choose **Level and learn** for nearby spell hunts and repeat solo field battles. Equip Water Cannon, check your gear and unlock travel to suitable areas. Azure checks actual enemy levels and experience gains. Equipment upgrades and story unlocks may require your help.
- Choose **Job quests** to run supported steps through Questionable. Azure checks required levels, spells and stage clears and can switch to a saved Blue Mage gearset. For **Blue Leading the Blue**, keep the Rainmaker available and leave one gearset slot and five inventory slots free. The starter path may open the job coffer, equip its gear and create a set. Check the tracker for manual steps.

## Solo dungeon spells

1. Install AutoDuty, vnavmesh and standard BossMod. Keep AI, automatic targeting and other rotations off, including Wrath and Rotation Solver. Leave AutoDuty idle. Run **Plugins → Test connections** in Azure.
2. Enable **Allow Dungeon Farming**, **Use AutoDuty for supported solo dungeon routes** and **Automatic Spell Preparation**. Under **Sources**, check for an automatic route. Use **Prefer** to choose a specific dungeon over an easier field source.
3. Start **Farm this spell** outside the dungeon on Blue Mage. Azure verifies your learned set and registers solo, unrestricted with level sync off by default. Optional sync and estimated fastest mode apply only to approved duties with the required gear and toolkit. AutoDuty follows one installed route. Azure handles combat and stops AutoDuty at the matching teacher. It waits for the enemy's action to resolve before finishing it. Some teachers need setup, such as lowering Galvanth's HP.
4. **Repeat solo dungeons until learned or stopped** is on by default in Settings. For supported solo AutoDuty routes, Azure recovers after a wipe, leaves normally and rechecks the spellbook outside. A confirmed lesson without the spell triggers another attempt when both repeat settings and Automatic Duty Retry are on. Turn repeat off to apply **Maximum Attempts Per Source** to failed learning rolls. A wipe gives no learning credit. Pause or stop to end automation. Check any pending Duty Finder invitation yourself. An unexpected duty, group, dialog or unconfirmed return may require your help.

The solo preset follows the supplied Blue Academy core plus White Wind and Mortal Flame when learned. Automatic sets prioritize mechanics, a safe opener and healing. For Tank Mimicry, apply Aetheric Mimicry to an appropriate tank before entry. Azure does not target other players to set it.

A matching path alone cannot guarantee a clear. Unsupported mechanics, unreadable paths and missing plugins stay guided. Without automatic traversal, Azure can still assist on **#41 Mind Blast** or **#10 Glower** within 22 yalms of the boss in the correct solo unrestricted dungeon. Handle travel and exit yourself in this mode. Four trial spells and two raid spells have solo opening encounter routes using MappingTheRealm directly. These require a 20-level advantage, appropriate gear and a solo loadout. Group duties remain manual.

## Guided objectives

- **Totems** are on Leveling. Open Achievements to populate unlock flags. Talk to Wayward Gaheel Ja, open the totem list and scroll to the free reward. Claim appears only when the seller, unlocked reward, visible row, price, inventory space and quantity match. Confirm manually and close the shop before using held totems. The game must confirm learning.
- **Weekly and achievement fights** stay guided. For guided ordinary stages, keep stage preparation on and turn off stage automation. Azure can prepare spells and optionally return to Ul'dah. Enter, fight and leave manually. The game must confirm the specific award.
- **Weekly Challenges** need the in-game briefing open for at least three seconds. Reopen after a fight to verify credit. You can schedule one preparation run this session. Changing character, logging out or stopping cancels the timer. Busy periods and imminent Scheduler reservations skip it.
- **Achievements and Log** distinguish unknown and incomplete. Open the in-game Achievements list for current flags. Blue Mage Log credit requires checking the native Log. A regular duty clear cannot prove the party met its conditions.
- **Spell sets** use at most 24 learned spells. The original slot order is saved before changes. Azure attempts restoration at stop or pause, preserving recovery data if the game is busy. A manual slot change prevents an overwrite. Manual preview sets stay equipped until restored or the plugin unloads.

## Integration and privacy

Azure runs locally. Character journals are keyed by a hash of the content ID. The read-only, in-process `Sentinel.SentinelAzure.Progress.v1` channel exposes a schema version, observation time, character key, level, spells, stages, quests, weekly challenges and achievements. The key is a stable pseudonym. No character name, raw content ID, movement commands, chat or history is sent through this channel. The channel returns an empty object during logout and unverified scans.

Hub can launch Azure and report readiness. Goals can filter achievements. Reset can show optional weekly tasks. Scheduler reservations take priority. Inventory observations are storage hints only. History can request a local Rewind capture for review. No export runs automatically. Duo coordination is manual. See the [integration and encounter review](docs/Integrations.md) for source links and limits.

## Build

Use Windows, the .NET 10 SDK, Python 3 and Dalamud API 15 development libraries. Run `python .github/package.py prepare`, `dotnet restore tests/Tests.csproj --locked-mode`, `dotnet run --project tests/Tests.csproj -c Release --no-restore` and `python .github/package.py check`. CI verifies pinned Core packages, the Hub contract, native ImGui pages, test cases and installer contents before publication.

### Hub controls

Active Workflows can start Complete Blue Mage when Azure is idle, resume a saved queue, pause or stop. Stop cancels the queue as in Azure. Local readiness, equipment and lease checks still apply. The status includes verified progress, failed attempts and an estimate when enough steps have completed. Rewind can receive numeric start, failure, cancellation and completion events locally. No Hub or Rewind installation is required.

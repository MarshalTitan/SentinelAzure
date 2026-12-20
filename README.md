# Sentinel Azure

Sentinel Azure is a standalone Blue Mage progression plugin for Dalamud API 15. Install it from the [Sentinel repository](https://raw.githubusercontent.com/MarshalTitan/Sentinel/main/repo.json), equip Blue Mage and open `/sazure`. The [testing matrix](TEST_MATRIX.md) distinguishes supervised automation from guidance. Live acceptance is pending.

## First run

1. Open **Plugins** and test connections. Use **vnavmesh** for routes and **Lifestream** for automatic teleports. **Questionable** is optional for supported job quests. The spellbook and guides work independently.
2. Start outside duties and parties. Dismiss your companion, stop navigation and turn off auto-targeting and other combat rotations. Unload BossMod Reborn for field learning if exclusive control cannot be confirmed.
3. Check **Dashboard**. Turn on Lifestream travel and approve the gil limit **per trip** if you want paid teleports. Both start off. To feed Goals and Reset, enable local progress sharing. **Settings** lets you change the limit and retry allowance. The defaults are 1,000 gil per approved trip, five attempts per source and no group content. The Queue page controls goal priority and spell-set recovery.
4. In **Spellbook**, search by spell, number, zone, enemy or ability. Open **Sources** for the recommended method, alternatives, requirements and estimated time. **Prefer** pins a source for this character. A pinned manual source takes precedence over an automatic route. Unpin it to restore normal ranking.
5. Try a single nearby **Auto** spell first. Supervise the pull and avoid hazards. Azure waits for the enemy's action response or effect before trying to finish the fight. Check the learned spell in game. Use **Spell Farming** for a selection, open-world objectives or all obtainable spells.
6. **Complete Blue Mage** reassesses progress between tasks. It can run an uncleared Stage 11 when it reaches that objective. Other stages offer guidance. The tracker identifies the current step. Stop or pause before giving another plugin control.

| Command | Action |
| --- | --- |
| `/sazure` | Open or toggle Azure |
| `/sazure book`, `/sazure farm`, `/sazure queue`, `/sazure settings` | Open a page |
| `/sazure pause`, `/sazure resume` | Save the queue or continue from a fresh scan |
| `/sazure stop` | Stop Azure, cancel a pending scheduled start and discard its queue |

## How Azure chooses a source

The default order starts with Whalaqee totems, regular field enemies, conditional field enemies and FATEs. It then considers the Carnivale, unrestricted dungeons, solo trials or raids, synced duties, groups and high-difficulty encounters. Level, equipment, travel, listed fares, unlocks, known spells and party size affect the result. Time, respawns, chance and solo difficulty are estimates. An available location can still require manual action.

The planner groups compatible spells in a region or duty, then orders field stops by map distance. Automatic runs select executable methods and replan after each result. A temporary failure defers that source for three minutes. Other work can continue during that interval. After the attempt cap, use **Reset limits and retry** on the paused queue to try again. With alternatives disabled, Azure stays with the initially attempted or pinned method. The same ranking is used for job quest gates, required stage spells and weekly or achievement prep.

[Source data and exceptions](Data/SOURCES.md) covers 488 records for 124 spells. The live spellbook supplies names, icons, ranks and learned flags. A new unindexed spell receives a native location hint when possible and requires a reviewed route for automation.

## Masked Carnivale Stage 11

For a first clear, open **Masked Carnivale**, select **11** and choose **Run stage 11**. **Complete Blue Mage** and saved stage selections use the same controller. Both stage preparation and Stage 11 automation default to on under **Settings**. Login and opening a guide never start the controller.

Azure prepares a learned set, walks to the Celestium Attendant with vnavmesh, checks the localized stage title, registers and accepts only the matching invitation. Travel from outside Ul'dah uses the existing Lifestream permission and fare cap. Leave other combat rotations, AI and automatic targeting off. Neither Questionable nor AutoDuty is required.

If you entered Stage 11 yourself, start or resume the relevant queue inside it. Azure checks the actual duty first and uses your equipped spells. Bring Hydro Pull, Sonic Boom or Water Cannon, or pair Sticky Tongue with Alpine Draft or The Ram's Voice. Azure uses the [Stage 11 mechanics](https://mage.blue/masked-carnivale/stages/11/) to group gas bombs and interrupt urgent casts in both acts.

The controller waits for results, requests a single exit when safe and advances only after the game reports the clear back outside. An unexpected queue, defeat, stalled action or missing confirmation pauses the run. Check the tracker and History before resuming. Pausing stops Azure's movement and actions. A previously accepted teleport or registration may finish. Verify live behavior under supervision.

## Guided objectives

- **Job quests and totems** are on Leveling. Open Achievements to populate unlock flags. Talk to Wayward Gaheel Ja, open the totem list and scroll to the free reward. Claim appears only when the seller, unlocked reward, visible row, price, inventory space and quantity match. Confirm manually and close the shop before using held totems. The game must confirm learning.
- **Masked Carnivale** includes 32 strategy cards and 60 acts. Configure required and excluded spells and maximum rank by stage. Azure can acquire supported prerequisites and equip a set. Guided runs allow optional return travel to Ul'dah and require you to enter, fight and leave. Azure watches for the actual clear or award before advancing.
- **Weekly Challenges** need the in-game briefing open for at least three seconds. Reopen after a fight to verify credit. You can schedule one preparation run this session. Changing character, logging out or stopping cancels the timer. Busy periods and imminent Scheduler reservations skip it.
- **Achievements and Log** distinguish unknown and incomplete. Open the in-game Achievements list for current flags. Blue Mage Log credit requires checking the native Log. A regular duty clear cannot prove the party met its conditions.
- **Spell sets** use at most 24 learned spells. The original slot order is saved before changes. Azure attempts restoration at stop or pause, preserving recovery data if the game is busy. A manual slot change prevents an overwrite. Manual preview sets stay equipped until restored or the plugin unloads.

## Integration and privacy

Azure runs locally. Character journals are keyed by a hash of the content ID. The read-only, in-process `Sentinel.SentinelAzure.Progress.v1` channel exposes a schema version, observation time, character key, level, spells, stages, quests, weekly challenges and achievements. The key is a stable pseudonym. No character name, raw content ID, movement commands, chat or history is sent through this channel. The channel returns an empty object during logout and unverified scans.

Hub can launch Azure and report readiness. Goals can filter achievements. Reset can show optional weekly tasks. Scheduler reservations take priority. Inventory observations are storage hints only. History can request a local Rewind capture for review. No export runs automatically. Duo coordination is manual. See the [integration and encounter review](docs/Integrations.md) for source links and limits.

## Build

Use Windows, the .NET 10 SDK, Python 3 and Dalamud API 15 development libraries. Run `python .github/package.py prepare`, `dotnet restore tests/Tests.csproj --locked-mode`, `dotnet run --project tests/Tests.csproj -c Release --no-restore` and `python .github/package.py check`. CI verifies pinned Core packages, the Hub contract, native ImGui pages, test cases and installer contents before publication.

# Azure spell acquisition data

[Spells.json](Spells.json) is an offline snapshot for the 124 spells in the installed English Blue Mage spellbook. The 488 routes include alternate enemies, separate spawn sites, event variants, duties, 13 Whalaqee totems and the starting quest. A source describes a way to learn the spell. Some require manual play, a special spawn, a particular quest, a treasure map or a party.

## Reading a record

- `Number` is the spellbook number. The player `ActionId` and spellbook `Icon` come from the game sheets. Physical damage subtypes are preserved in `Element`, including combinations such as Piercing/Fire.
- A source `Id` begins with the spellbook number. The rest identifies a duty, territory, enemy or event. Saved preferences and attempt counts use this key. Keep existing keys stable when correcting names or coordinates.
- Source `Ability` names the enemy action or the encounter mechanic. Source `ActionId` is populated only when the enemy action name resolves to one candidate. Multiple game actions can share a name. `EnemyId` refers to BNpcName. An omitted ID means callers need a name match or additional information.
- `X` and `Y` are map coordinates. Missing coordinates mean the site varies or is unknown. Map routes use the location on the player's deciphered map. Hunt marks require a current spawn. The same enemy can occur in different zones or at different camps.
- `Level` is a representative enemy level outdoors and the entry level in a duty. Blue Mage can encounter enemies above its level. `ItemLevel`, `Unrestricted` and `Players` describe duty settings and capacity. Capacity does not establish whether a particular party can finish.
- For totems, `RequiredSpells` counts distinct learned spells and `Stage` counts different completed Carnivale stages. For a Carnivale enemy, `Stage` identifies the actual stage. The vendor unlocks after Blue Leading the Blue. The character must use the item.
- `Prerequisites` lists spells needed by the automated tactic. For example, Azure uses Bristle for Empuse. Other active buffs can work manually.

## Sources and verification

The catalog combines factual spell numbers, locations, encounter names, unlock requirements and enemy observations. Conditions are written for Azure. Client data does not reveal the complete server-side learning table, and no automated check can establish that every community-reported route still works.

- The [official Blue Mage guide](https://na.finalfantasyxiv.com/jobguide/bluemage/) covers job mechanics. [Blue Magic Spellbook](https://ffxiv.consolegameswiki.com/wiki/Blue_Magic_Spellbook) and its linked acquisition, enemy, FATE, levequest and duty pages supplied primary community references. Examples include [White Wind](https://ffxiv.consolegameswiki.com/wiki/White_Wind), [Shock Strike](https://ffxiv.consolegameswiki.com/wiki/Shock_Strike), [Alpha Zu](https://ffxiv.consolegameswiki.com/wiki/Alpha_Zu), [Wayward Gaheel Ja](https://ffxiv.consolegameswiki.com/wiki/Wayward_Gaheel_Ja) and [Force Field](https://ffxiv.consolegameswiki.com/wiki/Force_Field).
- [Siliconera's acquisition guide by Brent Koepp](https://www.siliconera.com/all-ffxiv-blue-mage-spells-and-how-to-learn-them/) and [BlueMageSetBuilder's Sources.json](https://github.com/joshua88wa/FFXIV-Dalamud-BlueMageSetBuilder/blob/main/BlueMageSetBuilder/Sources.json) provided additional cross-checks. BlueMageSetBuilder is distributed under the [BSD Zero Clause license](https://github.com/joshua88wa/FFXIV-Dalamud-BlueMageSetBuilder/blob/main/LICENSE), copyright 2026 joshua88wa.
- English game rows were matched with [XIVAPI's FFXIV datamining sheets](https://github.com/xivapi/ffxiv-datamining/tree/master/csv/en). The final spell numbers, action IDs, ranks, icons, nonzero BNpcName IDs, territory IDs, duty IDs and totem item IDs were checked against the installed game using Lumina. No game images or wiki descriptions are bundled in this catalog. FINAL FANTASY XIV game content and names belong to Square Enix.
- A kill from [Galvanth](https://ffxiv.consolegameswiki.com/wiki/Mind_Blast) or [Coincounter](https://ffxiv.consolegameswiki.com/wiki/Glower) after the relevant cast has a documented unsynced guarantee. White Wind has reports of failure even with level sync. No numerical drop rates are asserted.
- In the [Survivor Rats](https://ffxiv.consolegameswiki.com/wiki/Survivor_Rats) FATE, the event page identifies Qiqirn Shellsweeper. [Neverreap](https://ffxiv.consolegameswiki.com/wiki/Neverreap) identifies Divine Dhalmel. [Nether Nix](https://ffxiv.consolegameswiki.com/wiki/Nether_Nix) is listed for the Aurum Vale. A conflicting report for Brayflox's Longstop (Hard) was left out pending confirmation.

## High-difficulty leads outside the runtime catalog

These 21 enemy and spell combinations have a matching encounter mechanic in another difficulty. A matching cast alone does not establish Blue Magic learning. Azure excludes them from recommendations, attempts and saved route choices. Confirm an actual spellbook unlock in the specified duty before promoting any row.

| Spell | Enemy | Duty |
| --- | --- | --- |
| 2 Flame Thrower | Omega | [Alphascape V3.0 (Savage)](https://ffxiv.consolegameswiki.com/wiki/Alphascape_V3.0_%28Savage%29) |
| 41 Mind Blast | Blaster | [Alexander - The Cuff of the Son (Savage)](https://ffxiv.consolegameswiki.com/wiki/Alexander_-_The_Cuff_of_the_Son_%28Savage%29) |
| 41 Mind Blast | Blaster | [Alexander - The Burden of the Son (Savage)](https://ffxiv.consolegameswiki.com/wiki/Alexander_-_The_Burden_of_the_Son_%28Savage%29) |
| 51 Protean Wave | Living Liquid | [Alexander - The Arm of the Father (Savage)](https://ffxiv.consolegameswiki.com/wiki/Alexander_-_The_Arm_of_the_Father_%28Savage%29) |
| 54 Kaltstrahl | Faust | [Alexander - The Fist of the Father (Savage)](https://ffxiv.consolegameswiki.com/wiki/Alexander_-_The_Fist_of_the_Father_%28Savage%29) |
| 54 Kaltstrahl | Sturm Doll | [Alexander - The Fist of the Father (Savage)](https://ffxiv.consolegameswiki.com/wiki/Alexander_-_The_Fist_of_the_Father_%28Savage%29) |
| 59 Gobskin | Hedge Gobknight | [Alexander - The Breath of the Creator (Savage)](https://ffxiv.consolegameswiki.com/wiki/Alexander_-_The_Breath_of_the_Creator_%28Savage%29) |
| 75 Devour | Rafflesia | [The Second Coil of Bahamut (Savage) - Turn 1](https://ffxiv.consolegameswiki.com/wiki/The_Second_Coil_of_Bahamut_-_Turn_1_%28Savage%29) |
| 80 J Kick | Brute Justice | [Alexander - The Burden of the Son (Savage)](https://ffxiv.consolegameswiki.com/wiki/Alexander_-_The_Burden_of_the_Son_%28Savage%29) |
| 86 Saintly Beam | Phantom Train | [Sigmascape V1.0 (Savage)](https://ffxiv.consolegameswiki.com/wiki/Sigmascape_V1.0_%28Savage%29) |
| 93 Blaze | Alte Roite | [Deltascape V1.0 (Savage)](https://ffxiv.consolegameswiki.com/wiki/Deltascape_V1.0_%28Savage%29) |
| 94 Mustard Bomb | Omega | [Alphascape V3.0 (Savage)](https://ffxiv.consolegameswiki.com/wiki/Alphascape_V3.0_%28Savage%29) |
| 101 Peripheral Synthesis | Omega | [Alphascape V3.0 (Savage)](https://ffxiv.consolegameswiki.com/wiki/Alphascape_V3.0_%28Savage%29) |
| 103 Phantom Flurry | Suzaku | [Hells' Kier (Extreme)](https://ffxiv.consolegameswiki.com/wiki/Hells%27_Kier_%28Extreme%29) |
| 104 Nightbloom | Tsukuyomi | [The Minstrel's Ballad: Tsukuyomi's Pain](https://ffxiv.consolegameswiki.com/wiki/The_Minstrel%27s_Ballad:_Tsukuyomi%27s_Pain) |
| 113 Ruby Dynamics | The Ruby Weapon | [Cinder Drift (Extreme)](https://ffxiv.consolegameswiki.com/wiki/Cinder_Drift_%28Extreme%29) |
| 114 Divination Rune | Titania | [The Dancing Plague (Extreme)](https://ffxiv.consolegameswiki.com/wiki/The_Dancing_Plague_%28Extreme%29) |
| 115 Dimensional Shift | Eden Prime | [Eden's Gate: Resurrection (Savage)](https://ffxiv.consolegameswiki.com/wiki/Eden%27s_Gate:_Resurrection_%28Savage%29) |
| 118 Winged Reprobation | Innocence | [The Crown of the Immaculate (Extreme)](https://ffxiv.consolegameswiki.com/wiki/The_Crown_of_the_Immaculate_%28Extreme%29) |
| 119 Laser Eye | Eden's Promise | [Eden's Promise: Eternity (Savage)](https://ffxiv.consolegameswiki.com/wiki/Eden%27s_Promise:_Eternity_%28Savage%29) |
| 124 Being Mortal | Titania | [The Dancing Plague (Extreme)](https://ffxiv.consolegameswiki.com/wiki/The_Dancing_Plague_%28Extreme%29) |

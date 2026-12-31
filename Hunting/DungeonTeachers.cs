namespace SentinelAzure;

// NameId is BNpcName. BaseId is BNpcBase (the actor's OID). Actions are
// enemy Action rows, never the spell learned by the player. PreferredRange
// is a suggested engagement distance in yalms from the teacher's hitbox.
internal sealed record DungeonTeacher(int Number,string SourceId,uint DutyId,uint TerritoryId,
    uint NameId,uint BaseId,uint[] Actions,float PreferredRange,bool Automatic,string Setup,
    string? AmbiguousName=null)
{
    internal bool Matches(uint nameId,uint baseId) => nameId==NameId && baseId==BaseId;
    internal bool Teaches(uint action) => action!=0 && Actions.Contains(action);
}

internal static class DungeonTeachers
{
    // Encounter facts checked against the installed ContentFinderCondition,
    // BNpcName, BNpcBase and Action sheets and the matching dungeon encounters in
    // https://github.com/awgil/ffxiv_bossmod/tree/f078ceb299fa9513e9fea13dd7e705fbdd81cbe6/BossMod.Modules
    // https://github.com/FFXIV-CombatReborn/BossmodReborn/tree/7ad6970e0e96f4c3f137933df72f69fabf62db96/BossMod/Modules
    // Acquisition constraints: https://ffxiv.consolegameswiki.com/wiki/Blue_Magic_Spellbook
    // Only use responses from the exact teacher. Matching visuals, helpers,
    // other enemies and the player's casts can all have the same action name.
    internal static readonly IReadOnlyList<DungeonTeacher> All =
    [
        // The dedicated quest encounters retain their own combat logic.
        new(41,"41:d2:galvanththedominator",2,1037,73,0x4C,[987],8,true,
            "Clear Galvanth's adds. Gently lower him below 45% HP if prompted."),
        new(10,"10:d5:coincounter",5,1331,1533,0x4B0D,[45743],8,true,
            "Move clear of Coincounter's beam and let Glower resolve."),

        // An omitted catalog EnemyId denotes a name shared by several rows.
        // Disambiguate the source here, then require BOTH live identifiers.
        new(28,"28:d5:misersmistress",5,1331,1532,0x4B0E,[45996],9,true,
            "Avoid the Bad Breath cone. Clear hostile fruit and seedlings after the cast."),
        new(16,"16:d6:manorjester",6,1040,426,0x111,[859],9,true,
            "Keep the Manor Jester alive and allow Ice Spikes. The Steward can be attacked."),
        new(43,"43:d8:hellbender",8,1041,1286,0x1AB,[982],9,true,
            "Step outside Peculiar Light. Break the Queer Bubble if trapped."),
        new(15,"15:d10:tonberryking",10,159,1547,0x374,[945],2,true,
            "Stay in melee for Sharpened Knife. Watch for the instant hit."),
        new(33,"33:d12:chimera",12,1303,1590,0x4900,[44237],8,true,
            "Move away for the Ram's Voice and close for the Dragon's Voice.","Chimera"),
        new(34,"34:d12:chimera",12,1303,1590,0x4900,[44238],2,true,
            "Move close for the Dragon's Voice and away for the Ram's Voice.","Chimera"),
        new(27,"27:d14:anantaboga",14,167,1696,0x5CC,[1072],2,true,
            "Let Anantaboga use the instant frontal attack on you."),
        // BNpcName 2259 is Symond. Zu is 2261. Hatch and Brood Rage come
        // from eggs and cannot confirm Flying Frenzy or Sonic Boom.
        new(4,"4:d17:zu",17,160,2261,0x8F4,[1489],8,true,
            "Engage Zu and break two eggs. Wait for Flying Frenzy and the stun to end.","Zu"),
        new(63,"63:d17:zu",17,160,2261,0x8F4,[1497],12,true,
            "Watch Zu's instant Sonic Boom. Leave the eggs intact.","Zu"),
        new(9,"9:d17:siren",17,160,2265,0x8EF,[1486],8,true,
            "Let Song of Torment finish. Watch the bleeding effect and incoming zombies.","Siren"),
        new(55,"55:d19:ash",19,350,2341,0x96F,[1702],9,true,
            "Avoid the weapons while waiting for Ash to use Abyssal Transfixion."),
        new(19,"19:d20:illuminaticommander",20,362,2548,0xAE7,[2182],9,true,
            "Dodge the ground circle. Only the Commander's Bomb Toss counts here."),
        new(2,"2:d20:gobmachinegvi",20,362,2547,0xAEC,[1931],2,true,
            "Watch the Gobmachine's instant frontal Flame Thrower."),
        new(52,"52:d27:yeti",27,1062,3040,0x3977,[29582],9,true,
            "Let Northerlies resolve and avoid the snowballs.","Yeti"),
        new(37,"37:d28:kraken",28,387,2904,0xCC0,[3069],9,true,
            "Watch the Kraken's frontal Ink Jet. The arms cannot teach it.","Kraken"),
        new(38,"38:d30:frumiouskoheelja",30,188,3091,0xDCA,[3212],9,true,
            "Watch the instant Fire Angon hit. Destroy Sacred Spears as they appear."),
        new(2,"2:d32:magitekgunship",32,1063,3373,0xE68,[3389],9,true,
            "Move out of the Gunship's frontal flames and wait for the initial cast.","Magitek Gunship"),
        new(50,"50:d36:opinicus",36,1366,3409,0xE8D,[3694],9,true,
            "Dodge the line from Opinicus while Alpine Draft resolves."),
        new(68,"68:d219:armoredweapon",219,1114,5562,0x193A,[7356],9,true,
            "Allow Launcher and recover HP after the roomwide hit."),
        new(97,"97:d279:kelpie",279,1172,6907,0x1FAB,[9809],9,true,
            "Wait for Kelpie's Hydro Pull. Avoid the arena edges."),

        // Teachers with additional mechanics stay guided unless explicitly
        // supported by the corresponding combat and set checks.
        new(11,"11:d14:megalithmarionette",14,167,1693,0x5D4,[1087],9,false,
            "Keep the Psycheflayer alive until it activates the Megalith Marionette."),
        new(11,"11:d18:gogmagolem",18,349,2285,0x94D,[1682],9,false,
            "Use the bombs to progress the Gogmagolem fight and wait for Plaincracker."),
        new(5,"5:d20:magitekvangobgiii",20,362,2549,0xAE9,[1940],3,true,
            "Lower the Vangob to half HP and wait for Drill Cannons."),
        new(75,"75:d22:decayinggourmand",22,363,2556,0xA80,[1846],9,false,
            "Bring help to free the trapped player after Devour."),
        new(57,"57:d22:arioch",22,363,2560,0xA8D,[1902],9,false,
            "Kill a Ranch Wamoura to bring Arioch down before waiting for Eerie Soundwave."),
        new(29,"29:d25:cucafera",25,365,2775,0xBB8,[2300],9,false,
            "Use the arena cannons and hold fire during Diamondback."),
        new(70,"70:d26:sabotenderguardia",26,367,3074,0xD13,[3112],9,false,
            "Keep the second boss alive until the Guardia appears and uses Cactguard."),
        new(40,"40:d28:karlabos",28,387,3014,0xCBA,[3060],9,true,
            "Clear Slime before Tail Screw and heal immediately afterward.","Karlabos"),
        new(61,"61:d41:queenhawk",41,511,4656,0x1432,[5233],9,false,
            "Allow Avail and then defeat the tethered Knight Hawks quickly.","Queen Hawk"),
        new(91,"91:d236:coeurlsmriti",236,663,6120,0x1B54,[8149],9,false,
            "Bring out Smriti and defeat Sruti first. Let Smriti use Basic Instinct."),
        new(90,"90:d236:ivoncoeurlfist",236,663,6117,0x1B56,[8174],9,false,
            "Wait for the crosshair and survive the shared damage."),
        new(89,"89:d284:genbu",284,742,6996,0x20BF,[10195,10878],9,false,
            "Break Genbu's barrier before the gauge fills during Hell of Waves."),
        new(102,"102:d536:qitiandasheng",536,768,7203,0x21D9,[11176,11177],9,false,
            "Dodge the two forms of Both Ends. The clone uses separate actions."),
        new(75,"75:d584:nullchu",584,788,7659,0x242F,[11855],9,false,
            "Keep the summoned plant alive for Nullchu to consume."),
        new(87,"87:d584:tokkapchi",584,788,7662,0x242B,[12604],9,false,
            "Keep the Mud Slime alive until Tokkapchi targets it with Feculent Flood."),
        new(120,"120:d649:aencthonlordofthelingeringgaze",649,821,8141,0x3F2,[8857],9,false,
            "Avoid the geysers and survive Candy Cane from the first boss."),
        new(123,"123:d652:therion",652,838,8210,0x27C1,[15575],9,false,
            "Take shelter beside the platform during Apokalypsis."),
        new(116,"116:d659:forgivenobscenity",659,822,8262,0x27CE,[15642],9,false,
            "Avoid the lines. Watch the original boss's Conviction Marcato."),
        new(111,"111:d746:mudman",746,933,9735,0x300C,[21634],9,false,
            "Wait for Peat Pelt and move clear of the mud.","Mudman")
    ];

    // Single arena or opening encounter within a bounded MTR approach.
    // These are deliberately separate from the AutoDuty path list.
    // BNpcName and duty data from xivapi/ffxiv-datamining (csv/en).
    // Boss OID and enemy Action rows from awgil/ffxiv_bossmod 40a496c9
    // and FFXIV-CombatReborn/BossmodReborn A1NFaust. No helper casts.
    internal static readonly IReadOnlyList<DungeonTeacher> Arenas =
    [
        new(45,"45:d56:ifrit",56,1045,1185,0xCF,[455],9,true,
            "Wait for Ifrit's Eruption and the delayed explosion. Destroy the infernal nail.","Ifrit"),
        new(33,"33:d74:dhormechimera",74,368,2162,0x6A3,[1104],8,true,
            "Move out of the Ram's Voice and close for the Dragon's Voice."),
        new(34,"34:d74:dhormechimera",74,368,2162,0x6A3,[1105],2,true,
            "Stay close for the Dragon's Voice and avoid the Ram's Voice."),
        new(47,"47:d77:ramuh",77,374,2832,0xBAB,[2274],2,true,
            "Stay in melee for Shock Strike. Clear Grey Arbiters after the strike.","Ramuh"),
        new(6,"6:d93:ads",93,241,1459,0x887,[1447],10,true,
            "Let the opening ADS finish High Voltage. Survive the paralysis and clear its nodes."),
        new(54,"54:d112:faust",112,442,3745,0x1160,[4370],2,true,
            "Take Faust's frontal attack at close range. A Sturm Doll hit is a separate action.")
    ];

    internal static bool Arena(AzureSource source) => source.Kind is "Trial" or "Raid";

    internal static DungeonTeacher? Find(AzureSource source)
    {
        if (!source.Unrestricted || source.Kind!="Dungeon" && !Arena(source)) return null;
        if (Arena(source) && source.Kind!=(source.DutyId is 93 or 112 ? "Raid":"Trial")) return null;
        var row=(Arena(source)?Arenas:All).FirstOrDefault(t=>t.SourceId==source.Id);
        if (row==null || row.DutyId!=source.DutyId || row.TerritoryId!=source.TerritoryId ||
            source.ActionId!=0 && !row.Teaches(source.ActionId)) return null;
        if (source.EnemyId!=0) return source.EnemyId==row.NameId ? row : null;
        return row.AmbiguousName!=null && row.AmbiguousName==source.Enemy ? row : null;
    }
}

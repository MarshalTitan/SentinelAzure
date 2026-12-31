using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using NativeEnemy=FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara;
using static SentinelAzure.HuntRules;

namespace SentinelAzure;

internal static class FieldSources
{
    // Never travel for an unconfirmed spawn. Only include B marks and
    // individual event lessons with a known enemy and a normal field tactic.
    internal static bool Nearby(AzureSource site)
    {
        if (site.Kind!="Fate" || site.EnemyId==0 || site.DutyId!=0 || site.TerritoryId==0 ||
            site.Enemy.Length==0 || site.Level<=0 || site.Ability.Length==0) return false;
        if (RankB(site)) return site.EnemyId is 2927 or 2929 or 2930 or 4354 or 4358 or 6005 or 6010 or 10637;
        int split=site.Id.IndexOf(':');
        return site.Condition.StartsWith("FATE ",StringComparison.Ordinal) && split>0 &&
            int.TryParse(site.Id.AsSpan(0,split),out int spell) &&
            spell is 5 or 10 or 11 or 12 or 16 or 17 or 18 or 19 or 23 or 28 or 31 or 40 or 50 or 52 or
                56 or 62 or 63 or 64 or 81 or 82;
    }

    internal static bool RankB(AzureSource site)=>site.Condition.StartsWith("Rank B elite mark.",StringComparison.Ordinal);

    internal static bool Event(AzureSource site,uint territory,string name,int level,int minimum,int maximum,
        bool running,long remaining,bool starting)
    {
        if (!running || remaining<=(starting?45:0) || level<minimum || level>maximum || minimum<1 ||
            territory!=site.TerritoryId || name.Length==0 || !Nearby(site) || RankB(site)) return false;
        var expected=site.Condition[5..].Split(". ",2)[0];
        return Key(name)==Key(expected);
    }

    // The same name in a different event or territory does not qualify.
    internal static AzureSource? Companion(int number,AzureSource site,Progress p,IReadOnlyCollection<int>? requested)
    {
        int other=number switch { 31=>32,32=>31,81=>82,82=>81,_=>0 };
        if (other==0 || site.EnemyId==0 || site.TerritoryId==0 || p.Learned.Contains(other) ||
            requested!=null && !requested.Contains(other)) return null;
        return p.LiveSpells.FirstOrDefault(x=>x.Number==other)?.Sources.Where(x=>
            x.EnemyId==site.EnemyId && x.TerritoryId==site.TerritoryId && x.Kind==site.Kind &&
            x.Level<=p.Level && x.Ability.Length>0 && x.Prerequisites.All(p.Learned.Contains) &&
            (x.Kind=="World" || Nearby(x) && x.Condition==site.Condition))
            .MinBy(x=>Math.Abs(site.X-x.X)+Math.Abs(site.Y-x.Y));
    }

    internal static (string? Miss,int? Learned) Review(Activity state,AzureSource? second,Progress p,
        bool observed,bool verified,bool fresh)
    {
        if (state is not (Activity.Attempt or Activity.Learned) || second==null || !p.Valid || !p.OnBlue)
            return default;
        int split=second.Id.IndexOf(':');
        if (split<=0 || !int.TryParse(second.Id.AsSpan(0,split),out int number) || number<=0) return default;
        if (p.Learned.Contains(number)) return (null,number);
        return observed && verified && fresh ? (second.Id,null) : default;
    }

    internal static bool WaitForSecond(bool primary,bool secondary,long sincePrimary,long elapsed) =>
        primary && !secondary && sincePrimary is >=0 and <18000 && elapsed<70000;

    // Prompt Sticky Tongue at range before switching to melee for Toad Oil.
    // A missing optional pull must never prevent the primary lesson.
    internal static int PositionSpell(int number,bool primary,bool secondary,long elapsed) =>
        number switch
        {
            31 when primary && !secondary => 32,
            32 when !secondary && !primary && elapsed<14000 => 31,
            _=>number
        };
}

internal sealed partial class Hunter
{
    private readonly Dictionary<string,(long At,bool Present)> spawnChecks=[];
    private ushort lockedFate;

    private bool NearbySpawn(AzureSource site)
    {
        if (!FieldSources.Nearby(site) || site.TerritoryId!=s.Client.TerritoryType ||
            !s.Framework.IsInFrameworkUpdateThread || s.Player.IsLevelSynced ||
            s.Objects.LocalPlayer is not {Address:not 0} local) return false;
        long now=Environment.TickCount64;
        if (spawnChecks.TryGetValue(site.Id,out var prior) && now-prior.At<900) return prior.Present;
        // Cache only an availability hint. Revalidate the actual actor from
        // the object table before the pull, then track the same event ID.
        bool present=Find(site,local,false,0)!=null;
        spawnChecks[site.Id]=(now,present);
        return present;
    }

    private static unsafe ushort EventId(IBattleNpc mob)=>((NativeEnemy*)mob.Address)->FateId;
    private static unsafe bool OtherClaim(IBattleNpc mob,IPlayerCharacter local)
    {
        var native=(NativeEnemy*)mob.Address;
        var tag=native->CombatTaggerId.Id;
        return native->CombatTagType!=0 && tag is not (0 or 0xE0000000) &&
            tag!=local.GameObjectId && tag!=local.EntityId;
    }

    private bool ValidFieldActor(AzureSource site,IBattleNpc mob,IPlayerCharacter local,bool starting)
    {
        if (!Live(mob) || mob.Level>local.Level || mob.StatusFlags.HasFlag(StatusFlags.Friend) ||
            OtherClaim(mob,local)) return false;
        ushort fate=EventId(mob);
        if (site.Kind!="Fate") return fate is 0 or ushort.MaxValue;
        if (!FieldSources.Nearby(site) || mob.NameId!=site.EnemyId || site.TerritoryId!=s.Client.TerritoryType ||
            !starting && fate!=lockedFate) return false;
        if (FieldSources.RankB(site)) return fate is 0 or ushort.MaxValue;
        if (fate is 0 or ushort.MaxValue) return false;
        for (int i=0;i<Math.Min(s.Fates.Length,64);i++)
        {
            var current=s.Fates[i];
            if (current==null || !s.Fates.IsValid(current) || current.FateId!=fate) continue;
            var row=s.Data.GetExcelSheet<Lumina.Excel.Sheets.Fate>(Dalamud.Game.ClientLanguage.English)
                .GetRowOrDefault(fate);
            return row is {} data && FieldSources.Event(site,current.TerritoryType.RowId,data.Name.ExtractText(),
                local.Level,current.Level,current.MaxLevel,current.State.ToString()=="Running",
                current.TimeRemaining,starting);
        }
        return false;
    }
}

// Do not treat a cached missing bit as another bad learning roll.
internal sealed class FieldScanProof
{
    private Progress? prior;
    private int count;
    internal bool Fresh=>count>=2;
    internal void Reset() { prior=null; count=0; }
    internal bool Sample(Progress p,bool combat)
    {
        if (combat || !p.Valid || !p.OnBlue) { Reset(); return false; }
        if (prior!=null && !ReferenceEquals(prior,p)) count++;
        prior=p;
        return Fresh;
    }
}

using Lumina.Excel.Sheets;

namespace SentinelAzure;

// Quest rows use the long Excel ID. Questionable expects the numeric quest
// ID without the Quest sheet prefix. Restrict delegation to reviewed paths.
internal static class QuestRules
{
    internal const uint Unlock=68728, Starter=68729, Blue=36;
    internal static uint ShortId(uint id)
    {
        if (id>=0x10000) id-=0x10000;
        return id is >=3192 and <=3199 or >=3732 and <=3737 or >=3989 and <=3994 or >=4773 and <=4778 ? id : 0;
    }

    internal static int Stage(Quest quest)
    {
        foreach (var required in quest.InstanceContent)
            if (StageFromInstance(required.RowId) is var stage && stage>0) return stage;
        return 0;
    }

    internal static int StageFromInstance(uint instance) =>
        instance is >=35001 and <=35032 ? (int)instance-35000 : 0;

    internal static bool HasFreeSlot(int index,int capacity) => index>=0 && index<capacity && index!=255;

    // All current Blue Mage paths require every preceding quest listed on
    // the row. External gates include the MSQ at each expansion boundary.
    internal static string? MissingPredecessor(Quest quest,Func<Quest,bool> completed,bool externalOnly)
    {
        foreach (var previous in quest.PreviousQuest)
        {
            if (previous.RowId==0 || externalOnly && ShortId(previous.RowId)!=0) continue;
            if (previous.ValueNullable is not {} row) return $"Cannot verify prerequisite quest {previous.RowId}.";
            if (!completed(row)) return $"Complete {row.Name.ExtractText()} first.";
        }
        return null;
    }

    internal static bool CanReadSpells(int level,bool onBlue,bool learnedFirst,bool completedStarter) =>
        learnedFirst || level==0 || !onBlue && !completedStarter && level==1;

    internal static string? CheckLevel(uint id,int level,int required,bool battleJob)
    {
        if (id==Unlock && (!battleJob || level<required))
            return $"Equip a level {required} or higher Disciple of War or Magic for Out of the Blue.";
        if (id!=Unlock && level<required) return $"Reach Blue Mage level {required} first.";
        return null;
    }

    internal static uint[] WithWaterCannon(uint[] equipped,uint action)
    {
        if (equipped.Length!=24 || action==0) return [];
        if (equipped.Contains(action)) return equipped;
        int free=Array.IndexOf(equipped,0u);
        if (free<0) return [];
        var result=equipped.ToArray();
        result[free]=action;
        return result;
    }

    internal static int BestSet(IEnumerable<(int Id,uint Job,int ItemLevel,bool Missing)> sets) =>
        sets.Where(x=>x.Id>=0 && x.Job==Blue && !x.Missing)
            .OrderByDescending(x=>x.ItemLevel).ThenBy(x=>x.Id).Select(x=>x.Id).FirstOrDefault(-1);
}

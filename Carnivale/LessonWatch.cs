using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using NativeActor=FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara;
using ActionRow=Lumina.Excel.Sheets.Action;
using static SentinelAzure.HuntRules;

namespace SentinelAzure;

internal sealed partial class StageCombat
{
    private readonly LessonWatch lessonWatch=new(s);
    internal bool WitnessedLesson => lessonWatch.Witnessed;
}

// A repeat run can be for one spell. Do not burn down the teacher or
// interrupt the requested ability. Mandatory defensive mechanics take priority.
internal sealed unsafe class LessonWatch(Services services)
{
    private ulong teacher;
    private uint sequence;
    private long heldSince;
    private bool witnessed;
    internal bool Witnessed => witnessed;
    internal void Reset()
    {
        teacher=sequence=0;
        heldSince=0;
        witnessed=false;
    }

    internal static bool Matches(AzureSource site,Foe e) => site.EnemyId!=0 ? e.NameId==site.EnemyId :
        site.Enemy.Length>0 && Key(e.Name)==Key(site.Enemy);

    internal static Intent Filter(Battle b,Foe teacher,Intent intent,string spell,bool witnessing,long since)
    {
        if (intent.Kind!=Play.Cast || !b.InCombat || intent.Target!=0 && intent.Target!=teacher.Id) return intent;
        if (witnessing && intent.Spell is 24 or 33 or 92 or 35 or 40 or 36)
            return Intent.Wait($"Watching {spell} finish.");
        if (!witnessing && (since>35000 || b.Hp<40)) return intent;
        if (intent.Spell is 7 or 12 or 13 or 16 or 18 or 20 or 23 or 24 or 29 or 30 or 31 or 57 or 58 or 59 or 73 or 107 or 108)
            return intent;
        if (teacher.Hp>56 && !witnessing) return intent;
        return Intent.Wait($"Holding damage for {spell}.");
    }

    internal Intent Protect(Battle b,PlannedSpell plan,Intent command,IPlayerCharacter player)
    {
        if (witnessed || plan.Pick.Source.Stage!=b.Stage) return command;
        var site=plan.Pick.Source;
        var actor=b.Targets.FirstOrDefault(x=>Matches(site,x) && (teacher==0 || x.Id==teacher));
        if (actor==null && teacher!=0 && b.Targets.All(x=>x.Id!=teacher))
        {
            // The same enemy can appear again during a later act.
            Reset();
            actor=b.Targets.FirstOrDefault(x=>Matches(site,x));
        }
        if (actor==null || services.Objects.SearchById(actor.Id) is not IBattleNpc mob ||
            mob.Address==0 || mob.BaseId!=actor.BaseId) return command;
        bool baseline=teacher==0;
        teacher=actor.Id;
        var ptr=(NativeActor*)mob.Address;
        var cast=ptr->GetCastInfo();
        string name=string.IsNullOrWhiteSpace(site.Ability)?plan.Spell.Name:site.Ability;
        string key=Key(name);
        bool Match(uint id) => id!=0 && (id==site.ActionId || key.Length!=0 &&
            services.Data.GetExcelSheet<ActionRow>(Dalamud.Game.ClientLanguage.English).GetRowOrDefault(id) is {} action &&
            Key(action.Name.ExtractText())==key);
        uint newest=sequence;
        void See(ulong source,uint seq,uint id,uint alternate)
        {
            if (source!=teacher || seq==0) return;
            if (!baseline && Effect(teacher,source,seq,sequence,id,alternate,Match)) witnessed=true;
            if (Later(seq,newest)) newest=seq;
        }
        void Effects(NativeActor* target)
        {
            var handler=target->GetActionEffectHandler();
            if (handler==null) return;
            foreach (ref var e in handler->IncomingEffects)
                if (e.ActionType==(byte)ActionType.Action) See(e.Source.Id,e.GlobalSequence,e.ActionId,e.SpellId);
        }
        if (cast!=null && cast->ResponseActionType==ActionType.Action)
            See(teacher,cast->ResponseGlobalSequence,cast->ResponseActionId,cast->ResponseSpellId);
        Effects(ptr);
        Effects((NativeActor*)player.Address);
        sequence=newest;
        if (witnessed) return command;
        if (heldSince==0 && b.InCombat) heldSince=b.Now;
        bool teaching=actor.Cast!=0 && (actor.Cast==site.ActionId || Key(actor.CastName)==key);
        return Filter(b,actor,command,name,teaching,b.Now-heldSince);
    }
}

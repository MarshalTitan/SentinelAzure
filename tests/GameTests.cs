namespace SentinelAzure;

internal static class GameTests
{
    internal static void Run()
    {
        int count=0;
        void Check(bool ok,string label)
        {
            if (!ok) throw new InvalidDataException("Game reader · "+label);
            ++count;
        }

        uint[] current=new uint[24];
        current[2]=11; current[13]=14; current[23]=51;
        uint[] target=GameReader.Layout(current,[51,68,92,11]);
        Check(target.Length==24 && target[2]==11 && target[23]==51,"existing slots preserved");
        Check(target[0]==68 && target[1]==92 && target[13]==0 && target.Count(n=>n!=0)==4,
            "new spells fill free slots, restricted spells removed");
        Check(current[13]==14 && current[0]==0,"original slots unchanged");
        Check(GameReader.Layout(current,[]).Length==0 && GameReader.Layout(current,[0]).Length==0 &&
            GameReader.Layout(current,[11,11]).Length==0,"reject empty, invalid and duplicate spells");
        uint[] many=Enumerable.Range(1,25).Select(i=>(uint)i).ToArray();
        Check(GameReader.Layout(current,many).Length==0 && GameReader.Layout(current,many[..24]).Distinct().Count()==24,
            "respect 24-slot maximum");
        var backup=new LoadoutRecovery { Original=current,Applied=target };
        Check(backup.Pending && backup.Matches(target) && backup.Matches(current),"restorable backup");
        Check(!backup.Matches(new uint[24]),"manual change preserved");
        backup.Clear();
        Check(!backup.Pending && backup.Matches(new uint[24]),"release restored backup");

        DateTime tuesday=new(2026,12,15,8,0,0,DateTimeKind.Utc);
        Check(GameReader.Reset(tuesday)==tuesday,"weekly reset is inclusive");
        Check(GameReader.Reset(tuesday.AddTicks(-1))==tuesday.AddDays(-7),"previous week before reset");
        Check(GameReader.Reset(tuesday.AddDays(5))==tuesday && GameReader.Reset(tuesday.AddDays(6))==tuesday,
            "Sunday and Monday keep the current week");
        Check(GameReader.BlueAchievement(2474,"") && GameReader.BlueAchievement(1,"Collect BLUE MAGIC") &&
            GameReader.BlueAchievement(2,"Masked Carnivale"),"achievement filters and meta achievement");
        Check(!GameReader.BlueAchievement(1,"Use Phantom Blue Mage") &&
            !GameReader.BlueAchievement(2,"Collect spells"),"unrelated achievements");

        bool Offer(uint expected=23310,uint visible=23310,uint actual=23310,uint quantity=1,
            bool owned=false,bool unavailable=false,bool verified=true,bool eligible=true,bool enabled=true) =>
            GameReader.VerifiedOffer(expected,visible,actual,quantity,owned,unavailable,verified,eligible,enabled);
        Check(Offer(),"visible free award matches the requested item and agent");
        Check(!Offer(visible:23311) && !Offer(actual:23311) && !Offer(0,0,0),"stale, wrong or empty rows rejected");
        Check(!Offer(quantity:2) && !Offer(owned:true) && !Offer(unavailable:true),"reject multiple, owned and locked rewards");
        Check(!Offer(verified:false) && !Offer(eligible:false) && !Offer(enabled:false),
            "reject unverified, ineligible or disabled rows");

        AzureSpell Spell(int n,string element,int rank=2,string type="Magic") =>
            new() {Number=n,Element=element,Type=type,Rank=rank};
        var p=new Progress { Valid=true, LiveSpells=[
            Spell(1,"Water",1), Spell(2,"Fire",4), Spell(5,"Piercing",2,"Physical"),
            Spell(11,"Earth"), Spell(13,"None",3), Spell(15,"Slashing",4,"Physical"),
            Spell(24,"Piercing",1,"Physical"), Spell(28,"None",3), Spell(33,"Ice"),
            Spell(38,"Piercing/Fire",3,"Physical"), Spell(46,"Blunt/Earth",5,"Physical"),
            Spell(50,"Wind"), Spell(53,"Lightning"), Spell(58,"None",3), Spell(73,"None"),
            Spell(93,"Ice"), Spell(108,"None",1), Spell(112,"Blunt",3,"Physical")] };
        p.Learned=p.LiveSpells.Select(s=>s.Number).ToHashSet();
        const LoadoutMode weekly=LoadoutMode.Weekly, feat=LoadoutMode.Achievement;
        Check(Restrictions.For(p,weekly,2).Warning.Length>0,"missing weekly rules explicit");
        p.WeeklyScores[2]=[9,6];
        var rules=Restrictions.For(p,weekly,2);
        Check(rules.Excluded.Contains(1) && rules.Excluded.Contains(46) &&
            !rules.Excluded.Contains(38) && !rules.Excluded.Contains(5),"single-element mastery and physical hybrids");
        Check(new[]{13,58,73,108,112}.All(rules.Excluded.Contains),"conditional and direct healing excluded");
        Check(Restrictions.Required(p,weekly,2).Single().Contains(38),"mastery requires an eligible cast");
        p.WeeklyScores[2]=[19,20];
        rules=Restrictions.For(p,weekly,2);
        Check(rules.Excluded.Contains(24) && rules.Excluded.Contains(2) &&
            !rules.Excluded.Contains(15) && !rules.Excluded.Contains(46),"advanced physical-only restriction");
        p.WeeklyScores[2]=[21,7];
        Check(Restrictions.For(p,weekly,2).MaxRank==2 && Restrictions.Required(p,weekly,2).Single().Single()==24,
            "rank-limited interrupt");
        p.WeeklyScores[2]=[30];
        Check(Restrictions.Required(p,weekly,2).SelectMany(g=>g).Order().SequenceEqual(new[]{13,58,73}),
            "weekly healing actions");
        p.WeeklyScores[2]=[22];
        Check(Restrictions.Required(p,weekly,2).SelectMany(g=>g).Distinct().Count()==4,"four distinct face spells");
        Check(Restrictions.Required(p,feat,32).Length==6 && Restrictions.Required(p,feat,25).Length==9,
            "elemental and total mastery");
        var perfect=Restrictions.For(p,feat,25);
        var set=Loadouts.Build(p.LiveSpells,p,feat,Restrictions.Required(p,feat,25),excluded:perfect.Excluded);
        Check(set.Ready && !set.Numbers.Contains(58) && set.Numbers.Contains(15) && set.Numbers.Contains(46),
            "Perfect Blue loadout contains all damage types and no heals");
        p.Learned.Remove(50);
        var gold=Loadouts.Build(p.LiveSpells,p,feat,Restrictions.Required(p,feat,32));
        Check(!gold.Ready && gold.Missing.Contains(50),"missing wind spell blocks mastery");
        Check(Restrictions.For(p,LoadoutMode.Carnivale,25).Excluded.Length==0 &&
            Restrictions.Required(p,LoadoutMode.Farming,2).Length==0,"independent modes");
        Console.WriteLine($"Game reader and restrictions · {count} checks passed");
    }
}

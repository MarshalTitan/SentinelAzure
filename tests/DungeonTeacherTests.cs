namespace SentinelAzure;

internal static class DungeonTeacherTests
{
    internal static void Run()
    {
        int checks=0;
        void Check(bool condition,string label)
        {
            if (!condition) throw new InvalidDataException("Dungeon teacher - "+label);
            ++checks;
        }
        var routes=Feature.Directory().SelectMany(spell=>spell.Sources.Select(source=>(spell,source)))
            .Where(x=>x.source.Kind=="Dungeon").ToDictionary(x=>x.source.Id);
        var all=DungeonTeachers.All;
        Check(all.Select(t=>t.SourceId).Distinct().Count()==all.Count,"unique source keys");
        foreach (var teacher in all)
        {
            var (spell,source)=routes[teacher.SourceId];
            Check(DungeonTeachers.Find(source)==teacher && teacher.Number==spell.Number,source.Id);
            Check(teacher.NameId!=0 && teacher.BaseId!=0 && teacher.Matches(teacher.NameId,teacher.BaseId)
                && !teacher.Matches(teacher.NameId,0) && !teacher.Matches(0,teacher.BaseId),"actor "+source.Id);
            Check(teacher.Actions.Length>0 && teacher.Actions.All(a=>a!=0 && teacher.Teaches(a))
                && !teacher.Teaches(0) && !teacher.Teaches(spell.ActionId),"enemy actions "+source.Id);
            Check(teacher.PreferredRange is >0 and <=22 && !string.IsNullOrWhiteSpace(teacher.Setup),"setup "+source.Id);
            foreach (var invalid in new[]
            {
                source with { Kind="Trial" }, source with { Unrestricted=false },
                source with { Id=source.Id+"-copy" },source with { TerritoryId=0 },
                source with { DutyId=0 },source with { EnemyId=teacher.NameId+1 },
                source with { ActionId=spell.ActionId },source with { EnemyId=0,Enemy="unrelated" }
            })
                Check(DungeonTeachers.Find(invalid)==null,"source mismatch "+source.Id);
            if (source.EnemyId!=0)
                Check(DungeonTeachers.Find(source with { EnemyId=0 })==null,"lost teacher identity "+source.Id);
            else
                Check(DungeonTeachers.Find(source with { EnemyId=teacher.NameId })==teacher,"resolved ID "+source.Id);
        }

        DungeonTeacher Auto(int n,uint duty) => all.Single(t=>t.Automatic && t.Number==n && t.DutyId==duty);
        Check(Auto(41,2).Matches(73,76) && Auto(41,2).Teaches(987),"Galvanth");
        Check(Auto(10,5).Matches(1533,0x4B0D) && Auto(10,5).Teaches(45743),"Coincounter");
        Check(Auto(19,20).Teaches(2182) && !Auto(19,20).Teaches(1921),"Commander's Bomb Toss only");
        Check(Auto(2,20).Teaches(1931) && !Auto(2,20).Teaches(3389) && Auto(2,32).Teaches(3389)
            && !Auto(2,32).Teaches(3390) && !Auto(2,32).Teaches(1931),"Flame Thrower variants");
        var frenzy=Auto(4,17);
        var sonic=Auto(63,17);
        Check(frenzy.Matches(2261,0x8F4) && !frenzy.Matches(2259,0x8F4) &&
            !frenzy.Matches(2267,0x8F7) && sonic.Matches(frenzy.NameId,frenzy.BaseId),"Zu, Symond and eggs");
        Check(frenzy.Teaches(1489) && !frenzy.Teaches(1544) && !frenzy.Teaches(1497)
            && sonic.Teaches(1497) && !sonic.Teaches(1489),"Brood Rage is not a teaching response");
        Check(Auto(9,17).Teaches(1486) && !Auto(9,17).Matches(2261,0x8F4),"Siren in the same dungeon");
        Check(Auto(33,12).Teaches(44237) && !Auto(33,12).Teaches(44238)
            && Auto(34,12).Teaches(44238) && !Auto(34,12).Teaches(44237),"same Chimera, different voices");
        Check(Auto(16,6).Matches(426,0x111) && !Auto(16,6).Matches(427,0x112),"Jester, not Steward");
        Check(all.Where(t=>t.Number is 5 or 29 or 40 or 61 or 75 or 91).All(t=>!t.Automatic),"manual mechanics");
        Check(DungeonTeachers.Find(routes["17:d4:blackbat"].source)==null,"unverified teacher");
        Console.WriteLine($"PASS {checks} dungeon teacher checks, {all.Count(t=>t.Automatic)} automatic sources");
    }
}

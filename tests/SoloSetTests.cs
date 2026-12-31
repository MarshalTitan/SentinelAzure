namespace SentinelAzure;

internal static class SoloSetTests
{
    internal static void Run()
    {
        int checks=0;
        void Check(bool ok,string message)
        {
            if (!ok) throw new InvalidDataException("Solo spell set - "+message);
            checks++;
        }

        var book=Feature.Directory();
        int[] core=[12,30,33,42,44,47,75,78,77,80,89,91,92,95,103,104,105,108,109,111,112,123];
        var p=new Progress
        {
            Valid=true, OnBlue=true, LiveSpells=book, Learned=[..book.Select(x=>x.Number)],
            Equipped=[8,21,22,24,91,100]
        };
        SpellSet Preview(LoadoutMode mode)=>Loadouts.Build(book,p,mode);
        void Contains(SpellSet set,params int[] numbers)
        {
            Check(set.Ready && numbers.All(set.Numbers.Contains),"expected "+string.Join(", ",numbers));
            Check(set.Numbers.Length<=24 && set.Numbers.Distinct().Count()==set.Numbers.Length &&
                set.Numbers.All(p.Learned.Contains),"only unique learned spells");
            Check(!set.Numbers.Any(n=>n is 8 or 21 or 22),"skip self-sacrifice fillers");
        }

        var solo=Preview(LoadoutMode.SoloDungeon);
        Check(solo.Numbers.SequenceEqual(core.Concat([13,121])),"22 solo slots and two flexible slots");
        var lesson=Loadouts.Dungeon(p,19);
        Contains(lesson,1,17,24,63,91,30,108,58,13,75,105,100,20,77,12);
        Check(lesson.Numbers.Length==24 && lesson.Numbers[0]==1,"Water Cannon retained at capacity");
        Check(!lesson.Numbers.Contains(95) && !lesson.Numbers.Contains(88),"Matra Magic wins the shared cooldown");
        Check(!lesson.Numbers.Contains(35) && !lesson.Numbers.Contains(36),"no Mind Blast setup in a full Bomb Toss set");
        Contains(Loadouts.Dungeon(p,41),1,17,24,36,35,20,91,30,77,75,105,108,100);
        Contains(Loadouts.Dungeon(p,40),1,91,73,58,108,100);
        Contains(Loadouts.Dungeon(p,5),1,91,36,35);
        p.Learned.Remove(100);
        Contains(Loadouts.Dungeon(p,10),1,95,75,108);
        p.Learned.Add(100);
        Contains(Preview(LoadoutMode.Farming),1,31,35,40,12,24,20,13,58,108,17,63,100);
        Contains(Preview(LoadoutMode.Leveling),1,17,63,100,108,58,13,24,36,99,33,92);
        var stage=Loadouts.Build(book,p,LoadoutMode.Carnivale,[[29],[7],[57],[24]],
            recommended:[91,..core],excluded:[44]);
        Contains(stage,29,7,57,24);
        Check(!stage.Numbers.Contains(91) && !stage.Numbers.Contains(44),"stage restrictions survive a full recommendation");

        p.Learned=[..core];
        Check(Preview(LoadoutMode.SoloDungeon).Numbers.SequenceEqual(core),"exact layout when only core spells are known");
        var missing=Loadouts.Dungeon(p,41);
        Check(!missing.Ready && missing.Missing.SequenceEqual([1]),"no dungeon start without Water Cannon");
        p.Learned=[1,17,24,63,95,91];
        Contains(Loadouts.Dungeon(p,41),1,17,24,63,95,91);
        foreach (var mode in new[]{LoadoutMode.Farming,LoadoutMode.Leveling,LoadoutMode.Carnivale,
            LoadoutMode.Weekly,LoadoutMode.Achievement})
        {
            var set=Preview(mode);
            Check(set.Ready && !set.Numbers.Contains(91),"exclude Basic Instinct from "+mode+" including fallback slots");
        }
        p.Learned=[1];
        Check(Loadouts.Dungeon(p,41) is { Ready:true,Numbers:[1] },"starter book does not require unlearned extras");
        Check(Preview(LoadoutMode.SoloDungeon) is { Ready:true,Numbers:[1] },"preview with starter spells");
        p.Valid=false;
        Check(!Loadouts.Dungeon(p,41).Ready,"invalid character data");
        Check(p.Equipped.SetEquals([8,21,22,24,91,100]),"selection leaves equipped slots unchanged");
        Console.WriteLine($"PASS {checks} solo, dungeon, field and stage spell set checks");
    }
}

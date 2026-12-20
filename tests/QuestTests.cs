namespace SentinelAzure;

internal static class QuestTests
{
    internal static void Run()
    {
        int count=0;
        void Check(bool value,string label)
        {
            if (!value) throw new InvalidDataException("Blue Mage quests · "+label);
            count++;
        }

        uint[] ids=[68728,68729,68730,68731,68732,68733,68734,68735,
            69268,69269,69270,69271,69272,69273,69525,69526,69527,69528,
            69529,69530,70309,70310,70311,70312,70313,70314];
        Check(ids.All(n=>QuestBridge.ShortId(n)==n-65536 && QuestBridge.ShortId(n-65536)==n-65536),
            "all 26 Questionable quest IDs");
        Check(Enumerable.Range(1,65535).Count(i=>QuestBridge.ShortId((uint)i)!=0)==26,
            "only reviewed quest routes delegated");
        Check(new uint[]{0,65536,70058,68728+65536,uint.MaxValue}.All(n=>QuestBridge.ShortId(n)==0),
            "no other quest type or high-bit alias");
        Check(QuestRules.StageFromInstance(35025)==25 && QuestRules.StageFromInstance(35030)==30 &&
            QuestRules.StageFromInstance(35031)==31 && QuestRules.StageFromInstance(35032)==32,"all stage gates");
        Check(QuestRules.StageFromInstance(35000)==0 && QuestRules.StageFromInstance(35033)==0 &&
            QuestRules.StageFromInstance(621)==0,"unrelated duty IDs excluded");
        Check(QuestRules.CheckLevel(68728,50,50,true)==null && QuestRules.CheckLevel(68728,100,50,false)!=null &&
            QuestRules.CheckLevel(68728,49,50,true)!=null,"unlock needs level 50 combat job");
        Check(QuestRules.CheckLevel(68729,1,1,true)==null && QuestRules.CheckLevel(70310,72,73,true)!=null,
            "starter and later level thresholds");
        Check(QuestRules.CanReadSpells(0,false,false,false) && QuestRules.CanReadSpells(1,false,false,false),
            "fresh unlock can reach starter equipment");
        Check(!QuestRules.CanReadSpells(42,false,false,true) && !QuestRules.CanReadSpells(1,true,false,true) &&
            QuestRules.CanReadSpells(1,true,true,false),"established spellbook requires a verified first spell");
        uint[] slots=new uint[24]; slots[0]=200; slots[15]=300;
        var equipped=QuestRules.WithWaterCannon(slots,11385);
        Check(equipped[0]==200 && equipped[1]==11385 && equipped[15]==300 && slots[1]==0,
            "Water Cannon uses an empty slot and keeps all other spells");
        Check(QuestRules.WithWaterCannon(equipped,11385).Count(x=>x==11385)==1,
            "Water Cannon not duplicated");
        Check(QuestRules.WithWaterCannon(Enumerable.Repeat(123u,24).ToArray(),11385).Length==0 &&
            QuestRules.WithWaterCannon([],11385).Length==0 && QuestRules.WithWaterCannon(slots,0).Length==0,
            "never replace an active spell or accept invalid client slots");
        Check(QuestRules.BestSet([(1,21,700,false),(2,36,400,false),(3,36,500,false),(4,36,600,true)])==3,
            "strongest complete saved Blue Mage set");
        Check(QuestRules.BestSet([(6,36,500,false),(4,36,500,false)])==4,"deterministic tied gearsets");
        Check(QuestRules.BestSet([])==-1 && QuestRules.BestSet([(3,36,300,true)])==-1,
            "no gearset creation during job switch");
        Check(QuestRules.HasFreeSlot(0,100) && QuestRules.HasFreeSlot(99,100) &&
            !QuestRules.HasFreeSlot(-1,100) && !QuestRules.HasFreeSlot(255,100) &&
            !QuestRules.HasFreeSlot(100,100),"full gearset sentinel and slot bounds");
        Console.WriteLine($"Blue Mage quest checks · {count} passed");
    }
}

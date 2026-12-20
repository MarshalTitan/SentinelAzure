using System.Numerics;
using static SentinelAzure.ApproachRules;

namespace SentinelAzure;

internal static class ApproachTests
{
    internal static void Run()
    {
        int count=0;
        void Check(bool ok,string label)
        {
            if (!ok) throw new InvalidDataException("Celestium travel - "+label);
            count++;
        }

        // Confirmed zone changes advance the journey. A request accepted
        // by an IPC provider is not proof that teleportation succeeded.
        const uint startingZone=1189;
        Check(Expected(Leg.Start,startingZone,startingZone),"current territory");
        Check(!Expected(Leg.Start,startingZone,Nald),"unrequested change");
        Check(Expected(Leg.Teleport,startingZone,startingZone) && Expected(Leg.Teleport,startingZone,Nald),
            "wait for teleport to the plaza");
        Check(!Expected(Leg.Teleport,startingZone,Thal),"skip no part of the teleport");
        Check(Expected(Leg.Shard,Nald,Nald) && Expected(Leg.Shard,Nald,Thal),"Nald to Thal transfer");
        Check(Expected(Leg.Crossing,Nald,Thal) && !Expected(Leg.Crossing,Nald,140) &&
            !Expected(Leg.Crossing,Nald,141),"walking only into Thal");
        Check(Expected(Leg.Final,Thal,Thal) && !Expected(Leg.Final,Thal,Nald),"final leg stays in Thal");
        Check(Affordable(0,0) && !Affordable(1,0),"no paid travel without allowance");
        Check(Affordable(800,800) && !Affordable(801,800) && !Affordable(uint.MaxValue,-1),"fare limit");
        Check(SelectShard(9,_=>true)==36,"prefer Miners' Guild from the plaza");
        Check(SelectShard(33,id=>id!=36)==50 && SelectShard(34,id=>id is 34 or 47)==47,"unlocked alternatives");
        Check(SelectShard(9,id=>id==9)==0 && SelectShard(9,id=>id!=9)==0,"both ends must be unlocked");
        Check(SelectShard(0,_=>true)==0 && SelectShard(999,_=>true)==0,"no teleport outside active city network");
        Check(!UseWalkingFallback(Leg.Shard,Nald,false,14999) && !UseWalkingFallback(Leg.Shard,Nald,true,18000),
            "do not interrupt a transfer");
        Check(UseWalkingFallback(Leg.Shard,Nald,false,15000) && !UseWalkingFallback(Leg.Shard,Thal,false,30000) &&
            !UseWalkingFallback(Leg.Teleport,Nald,false,30000),"idle unconfirmed shard falls back to walking");

        var gates=GatesFrom(new(-144.509f,-1.350586f,-169.6591f));
        Check(gates.Length==5 && gates.Distinct().Count()==5,"all five verified crossings");
        Check(gates[0]==new Vector3(-115.583f,11.05299f,-8.992299f),"nearest gate to the plaza");
        Check(GatesFrom(new(100,8,-106))[0]==new Vector3(98.8899f,8.211078f,-105.4114f),"nearest eastern gate");
        var miners=new Vector3(33.52188f,13.23228f,113.2191f);
        Check(ValidWalk(miners,Attendant,Attendant,[miners,Attendant]),"path to the Celestium from Miners' Guild");
        Check(!ValidWalk(miners,Attendant,Attendant,[]) &&
            !ValidWalk(miners,Attendant,Attendant,[Attendant+Vector3.UnitX*3]),"empty and partial routes");
        Check(!ValidWalk(miners,Attendant,Attendant,[new Vector3(float.NaN,0,0),Attendant]),"invalid waypoint");
        Check(!ValidWalk(miners,Attendant,Attendant+Vector3.UnitY*10,[Attendant]),"wrong elevation");
        Check(InReach(Thal,Attendant,1026926,Attendant,true) &&
            InReach(Thal,Attendant+2.75f*Vector3.UnitZ,1028432,Attendant,true),"both live attendant variants");
        Check(!InReach(Thal,Attendant,1026926,Attendant,false) &&
            !InReach(Thal,Attendant,0,Attendant,true),"location alone never confirms an attendant");
        Check(!InReach(Nald,Attendant,1026926,Attendant,true) &&
            !InReach(Thal,miners,1026926,miners,true),"wrong zone and implausible position");
        Check(!InReach(Thal,Attendant+Vector3.UnitY*3,1026926,Attendant,true),"outside interaction range");
        Console.WriteLine($"PASS {count} Celestium travel, fallback and arrival checks");
    }
}

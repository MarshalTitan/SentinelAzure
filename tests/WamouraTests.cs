using static SentinelAzure.WamouraRules;

namespace SentinelAzure;

internal static class WamouraTests
{
    internal static void Run()
    {
        int count=0;
        void Check(bool good,string name)
        {
            if (!good) throw new InvalidDataException("Exuviation - "+name);
            count++;
        }
        Check(ValidPair(401,9249,3510,100,200,25),"Window Wamouracampa");
        Check(ValidPair(401,9249,3509,100,200,36),"Window Wamoura");
        Check(!ValidPair(401,9249,3510,100,100,23),"require distinct actors");
        Check(!ValidPair(401,9249,3510,100,0xE0000000,10),"reject invalid ID");
        Check(!ValidPair(363,9249,3510,100,200,25),"no dungeon routing");
        Check(!ValidPair(401,3509,3510,100,200,25),"wrong healer");
        Check(!ValidPair(401,9249,9249,100,200,25),"second teacher is not an ally");
        Check(!ValidPair(401,9249,3510,100,200,37) && !ValidPair(401,9249,3510,100,200,float.NaN),
            "separated or invalid targets");
        Check(Trigger(false,true,true,100,100,0)==HuntRules.Missile,"controlled half damage first");
        Check(Trigger(false,false,true,100,100,0)==11423,"limited Sardine alternative");
        Check(Trigger(false,false,true,100,100,3)==0 && Trigger(false,true,false,100,100,5)==0,"bounded attempts");
        Check(Trigger(false,true,true,64,100,0)==0 && Trigger(false,true,true,1,1,0)==0,"avoid overdamage");
        Check(Trigger(true,true,true,100,100,0)==0,"no more triggering after cast proof");
        for(int flags=0;flags<16;flags++)
        {
            ulong next=Finish((flags&1)!=0,(flags&2)!=0,(flags&4)!=0,(flags&8)!=0,100,200);
            ulong expected=flags switch {7=>200,11 or 15=>100,_=>0};
            Check(next==expected,"require cast and ownership, clear helper before teacher");
        }
        Console.WriteLine($"PASS {count} paired Exuviation checks");
    }
}

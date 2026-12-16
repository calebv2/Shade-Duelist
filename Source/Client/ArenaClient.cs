using Alta.Networking;
using System;
using System.Globalization;

namespace ShadeDuelistMod
{
    // ATT instantiates, positions, moves and removes the root. Only the three
    // gate fractions need a separate message. Never synthesize a second hall.
    internal static class ArenaClient
    {
        static string next;
        static object owner;
        // This player's level on the difficulty board (0 = not told yet).
        static int picked;
        static object pickedOn;
        internal static void Receive(string text)
        {
            if(text!=null&&text.StartsWith("pick|",StringComparison.Ordinal))
            {
                int level;
                if(int.TryParse(text.Substring(5),NumberStyles.None,ArenaHall.Inv,out level)&&ArenaLevels.Valid(level)){picked=level;pickedOn=JoinedServerInfo.Current;}
                return;
            }
            if(text!=null&&text.Length<=90){owner=JoinedServerInfo.Current;next=text;}
        }
        internal static void Update()
        {
            Rows();
            if(next==null)return;
            var text=next;next=null;
            if(!Core.Instance.Net.Available||!ReferenceEquals(owner,JoinedServerInfo.Current))return;
            uint id=0;
            float a=0,b=0,c=0;
            if(text!="off")
            {
                var parts=text.Split('|');
                if(parts.Length!=4||!uint.TryParse(parts[0],NumberStyles.None,ArenaHall.Inv,out id)||
                   !Fraction(parts[1],out a)||!Fraction(parts[2],out b)||!Fraction(parts[3],out c))return;
            }
            foreach(var anchor in ArenaPrefab.Loaded)
            {
                if(!anchor||!anchor.Usable)continue;
                bool current=text!="off"&&id==anchor.Entity.Identifier;
                var g=anchor.Hall.Gates;
                g.outer.Pose(current?a:0);g.inner.Pose(current?b:0);g.exit.Pose(current?c:0);
            }
        }
        static void Rows()
        {
            int level=ReferenceEquals(pickedOn,JoinedServerInfo.Current)?picked:0;
            foreach(var anchor in ArenaPrefab.Loaded)
            {
                if(!anchor||!anchor.Usable||anchor.Hall==null||anchor.Hall.LevelRows==null)continue;
                var rows=anchor.Hall.LevelRows;
                for(int i=0;i<rows.Length;i++)if(rows[i]&&rows[i].activeSelf!=(i+1==level))rows[i].SetActive(i+1==level);
            }
        }
        static bool Fraction(string v,out float f)
        {
            return float.TryParse(v,NumberStyles.Float,ArenaHall.Inv,out f)&&f>=0&&f<=1;
        }
    }
}
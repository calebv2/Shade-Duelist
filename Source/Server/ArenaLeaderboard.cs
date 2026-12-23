using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

namespace ShadeDuelistMod
{
    // The Hearthring leaderboard, built from the fight history (hearthring-fights.csv) and kept as one
    // Discord message that is edited whenever the standings change. Ranked by the hardest level a player
    // has beaten, then by their fastest win at that level. Practice wins count: they are real wins.
    // It shows names, levels and times only, never loot.
    internal static class ArenaLeaderboard
    {
        internal const int Shown=10;
        static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        static string HistoryFile => Path.Combine(ShadeFiles.Folder,"hearthring-fights.csv");
        static string StateFile => Path.Combine(ShadeFiles.Folder,"leaderboard.json");
        static readonly object gate=new object();
        static bool busy,again;

        sealed class State { public string messageId=""; public string text=""; }

        internal sealed class Entry
        {
            internal int Account;internal string Name="";internal int Level;internal int Seconds=int.MaxValue;internal int Wins;internal DateTime At;
        }

        // One CSV line into its fields (quotes and doubled quotes as ArenaHistory.Csv writes them).
        internal static List<string> Split(string line)
        {
            var fields=new List<string>();var sb=new StringBuilder();bool quoted=false;
            for(int i=0;i<line.Length;i++)
            {
                char c=line[i];
                if(quoted){if(c=='"'){if(i+1<line.Length&&line[i+1]=='"'){sb.Append('"');i++;}else quoted=false;}else sb.Append(c);}
                else if(c=='"')quoted=true;
                else if(c==','){fields.Add(sb.ToString());sb.Length=0;}
                else sb.Append(c);
            }
            fields.Add(sb.ToString());
            return fields;
        }
        static string Unguard(string name){return name.Length>1&&name[0]=='\''&&"=+-@".IndexOf(name[1])>=0?name.Substring(1):name;}

        internal static List<Entry> Rank(IEnumerable<string> lines)
        {
            var best=new Dictionary<int,Entry>();
            foreach(var line in lines)
            {
                if(string.IsNullOrEmpty(line)||line.StartsWith("started_utc"))continue;
                var f=Split(line);if(f.Count<8||f[5]!="won")continue;
                int account,seconds,level;DateTime at;
                if(!int.TryParse(f[4],NumberStyles.Integer,Inv,out account)||account==0)continue;
                if(!int.TryParse(f[2],NumberStyles.Integer,Inv,out seconds)||!int.TryParse(f[7],NumberStyles.Integer,Inv,out level)||!ArenaLevels.Valid(level))continue;
                DateTime.TryParseExact(f[1],"yyyy-MM-dd HH:mm:ss",Inv,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out at);
                Entry e;if(!best.TryGetValue(account,out e))best[account]=e=new Entry{Account=account};
                e.Wins++;e.Name=Unguard(f[3]);
                if(level>e.Level||level==e.Level&&seconds<e.Seconds){e.Level=level;e.Seconds=seconds;e.At=at;}
            }
            return best.Values.OrderByDescending(e=>e.Level).ThenBy(e=>e.Seconds).ThenBy(e=>e.At).ToList();
        }

        internal static string Text(List<Entry> ranked,DateTime now)
        {
            var sb=new StringBuilder();
            sb.Append("\uD83C\uDFC6 **Hearthring leaderboard**\n");
            sb.Append("Ranked by the hardest level beaten, then the fastest win at that level.\n\n");
            if(ranked.Count==0)sb.Append("Nobody has beaten the Shade yet.\n");
            string[] medals={"\uD83E\uDD47","\uD83E\uDD48","\uD83E\uDD49"};
            for(int i=0;i<ranked.Count&&i<Shown;i++)
            {
                var e=ranked[i];
                sb.Append(i<3?medals[i]:(i+1).ToString(Inv)+".").Append(" **").Append(ArenaAnnounce.Escape(e.Name)).Append("**: level ")
                  .Append(ArenaLevels.Label(e.Level)).Append(" in ").Append(ArenaAnnounce.Duration(e.Seconds))
                  .Append(" (").Append(e.Wins).Append(e.Wins==1?" win)":" wins)").Append('\n');
            }
            int wins=ranked.Sum(e=>e.Wins);
            sb.Append("\n_").Append(wins).Append(wins==1?" win":" wins").Append(" by ").Append(ranked.Count).Append(ranked.Count==1?" player":" players")
              .Append(". Updated ").Append(now.ToString("yyyy-MM-dd HH:mm",Inv)).Append(" UTC._");
            return sb.ToString();
        }

        static List<Entry> Load()
        {
            var path=HistoryFile;if(!File.Exists(path))return new List<Entry>();
            using(var s=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))
            using(var r=new StreamReader(s,Encoding.UTF8))
            {
                var lines=new List<string>();string l;while((l=r.ReadLine())!=null)lines.Add(l);
                return Rank(lines);
            }
        }
        // Console: the board as text.
        internal static string Show()
        {
            try{return Text(Load(),DateTime.UtcNow);}catch(Exception e){return "Leaderboard: "+e.Message;}
        }

        // Brings the Discord message up to date (off the game thread). fresh: post a new message instead of editing.
        internal static void Refresh(bool fresh=false)
        {
            if(ArenaAnnounce.Url()==null)return;
            lock(gate){if(busy){again=true;return;}busy=true;}
            System.Threading.ThreadPool.QueueUserWorkItem(_=>
            {
                try{for(;;){Publish(fresh);fresh=false;lock(gate){if(!again){busy=false;return;}again=false;}}}
                catch(Exception e){Core.Warn("ARENA_BOARD_FAILED "+e.GetType().Name+" "+e.Message);lock(gate){busy=false;again=false;}}
            });
        }
        static void Publish(bool fresh)
        {
            var url=ArenaAnnounce.Url();if(url==null)return;
            var ranked=Load();
            State state=null;
            try{if(File.Exists(StateFile))state=JsonConvert.DeserializeObject<State>(File.ReadAllText(StateFile));}catch{}
            if(state==null)state=new State();
            // The timestamp alone never changes the board: compare without it.
            string body=Text(ranked,DateTime.UtcNow),core=Text(ranked,DateTime.MinValue);
            if(!fresh&&state.messageId.Length>0&&state.text==core)return;
            var payload=JsonConvert.SerializeObject(new Dictionary<string,string>{{"content",body}});
            string id=null;int code;
            if(!fresh&&state.messageId.Length>0)
            {
                ArenaAnnounce.Request(MessageUrl(url,state.messageId),"PATCH",payload,out code);
                if(code>=200&&code<300)id=state.messageId;
                else Core.Warn("ARENA_BOARD edit failed (HTTP "+code+"), posting a new message");
            }
            if(id==null)
            {
                var reply=ArenaAnnounce.Request(PostUrl(url),"POST",payload,out code);
                if(code<200||code>=300){Core.Warn("ARENA_BOARD post failed (HTTP "+code+")");return;}
                try{id=(string)Newtonsoft.Json.Linq.JObject.Parse(reply)["id"];}catch{id=null;}
                if(string.IsNullOrEmpty(id)){Core.Warn("ARENA_BOARD posted, but no message id came back; it will be posted again next time");return;}
            }
            state.messageId=id;state.text=core;
            ShadeFiles.WriteAtomic(StateFile,JsonConvert.SerializeObject(state,Formatting.Indented));
            Core.Log("ARENA_BOARD updated ("+ranked.Count+" players)");
        }
        // Discord's own webhooks need ?wait=true to answer with the message; the ATT bot's route always answers.
        static string PostUrl(string url){return url.IndexOf("discord.com/api/webhooks",StringComparison.OrdinalIgnoreCase)>=0&&url.IndexOf('?')<0?url+"?wait=true":url;}
        static string MessageUrl(string url,string id){int q=url.IndexOf('?');var b=q>=0?url.Substring(0,q):url;return b.TrimEnd('/')+"/messages/"+id;}
    }
}

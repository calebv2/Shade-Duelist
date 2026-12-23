using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace ShadeDuelistMod
{
    // Every Hearthring duel, one line each, in UserData/ShadeDuelist/hearthring-fights.csv.
    // The file is only ever appended to (never rewritten), so it survives restarts and resets of the
    // winners list. It opens in any spreadsheet. Times are UTC.
    internal static class ArenaHistory
    {
        internal const string Header="started_utc,ended_utc,seconds,player,account,result,reason,difficulty,shade_health_left_pct,player_health_left_pct,hits_on_shade,hits_on_player";
        static string File_ => Path.Combine(ShadeFiles.Folder,"hearthring-fights.csv");
        static readonly CultureInfo Inv=CultureInfo.InvariantCulture;

        internal sealed class Fight
        {
            internal DateTime Started;internal string Player="";internal int Account;internal int Difficulty;internal bool Practice;
            internal string Id => Account+"-"+((long)(Started-new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalSeconds);
        }
        // result: won, lost, left (the challenger walked out or disconnected), stopped (the server cut it short)
        internal static string Line(Fight f,DateTime ended,string result,string reason,int shadeHpPct,int playerHpPct,int hitsOnShade,int hitsOnPlayer)
        {
            return string.Join(",",new[]{
                f.Started.ToString("yyyy-MM-dd HH:mm:ss",Inv),ended.ToString("yyyy-MM-dd HH:mm:ss",Inv),
                Math.Max(0,(int)Math.Round((ended-f.Started).TotalSeconds)).ToString(Inv),
                Csv(f.Player),f.Account.ToString(Inv),result,Csv(reason??""),f.Difficulty.ToString(Inv),
                shadeHpPct.ToString(Inv),playerHpPct.ToString(Inv),hitsOnShade.ToString(Inv),hitsOnPlayer.ToString(Inv)});
        }
        internal static string Csv(string s)
        {
            s=(s??"").Replace("\r"," ").Replace("\n"," ");
            // A leading = + - @ would be read as a formula by a spreadsheet.
            if(s.Length>0&&"=+-@".IndexOf(s[0])>=0)s="'"+s;
            return s.IndexOfAny(new[]{',','"'})>=0?"\""+s.Replace("\"","\"\"")+"\"":s;
        }
        internal static void Write(string line)
        {
            try
            {
                Directory.CreateDirectory(ShadeFiles.Folder);
                var path=File_;
                var text=(File.Exists(path)&&new FileInfo(path).Length>0?"":Header+"\n")+line+"\n";
                File.AppendAllText(path,text,new UTF8Encoding(false));
                Core.Log("ARENA_HISTORY "+line);
            }
            catch(Exception e){Core.Warn("ARENA_HISTORY_FAILED "+e.Message+" | "+line);}
        }
        // The last n fights, newest first, for the console.
        internal static string Recent(int n)
        {
            var path=File_;
            if(!File.Exists(path))return "No Hearthring fights recorded yet ("+path+").";
            var lines=File.ReadAllLines(path).Where(l=>l.Length>0&&!l.StartsWith("started_utc")).ToList();
            if(lines.Count==0)return "No Hearthring fights recorded yet.";
            var sb=new StringBuilder();
            sb.AppendLine(lines.Count+" fights in "+path+". Latest "+Math.Min(n,lines.Count)+":");
            for(int i=lines.Count-1;i>=0&&i>=lines.Count-n;i--)sb.AppendLine(lines[i]);
            return sb.ToString().TrimEnd();
        }
    }
}

namespace ShadeDuelistMod
{
    // Posts each Hearthring duel's start and result as {"content": text} to a Discord-style webhook.
    // The address (with its secret) lives only on the server, in UserData/ShadeDuelist/discord.json:
    //   { "webhook": "https://discord.com/api/webhooks/<id>/<token>", "leaderboard": "<optional other webhook>" }
    // No file, or an empty address, means nothing is posted. The file is read again for every post.
    internal static class ArenaAnnounce
    {
        static string ConfigFile => System.IO.Path.Combine(ShadeFiles.Folder,"discord.json");
        sealed class Config { public string webhook=""; public string leaderboard=""; }
        static string Webhook(bool board=false)
        {
            try
            {
                if(!System.IO.File.Exists(ConfigFile))return null;
                var c=Newtonsoft.Json.JsonConvert.DeserializeObject<Config>(System.IO.File.ReadAllText(ConfigFile));
                var url=(board&&!string.IsNullOrEmpty(c?.leaderboard?.Trim())?c.leaderboard:c?.webhook)?.Trim();
                return !string.IsNullOrEmpty(url)&&(url.StartsWith("http://")||url.StartsWith("https://"))?url:null;
            }
            catch(Exception e){Core.Warn("ARENA_DISCORD_CONFIG "+e.Message);return null;}
        }
        // The leaderboard can go to its own channel: "leaderboard" in discord.json (else the fight posts' "webhook").
        internal static string BoardUrl(){return Webhook(true);}
        // One request on the calling thread (the leaderboard runs it off the game thread). Returns the reply body.
        internal static string Request(string url,string method,string body,out int code)
        {
            code=0;
            try
            {
                var req=(System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
                req.Method=method;req.ContentType="application/json";req.Timeout=8000;req.ReadWriteTimeout=8000;
                var bytes=System.Text.Encoding.UTF8.GetBytes(body);req.ContentLength=bytes.Length;
                using(var s=req.GetRequestStream())s.Write(bytes,0,bytes.Length);
                using(var r=(System.Net.HttpWebResponse)req.GetResponse())
                using(var sr=new System.IO.StreamReader(r.GetResponseStream()))
                {code=(int)r.StatusCode;return sr.ReadToEnd();}
            }
            catch(System.Net.WebException e){code=e.Response is System.Net.HttpWebResponse h?(int)h.StatusCode:0;return "";}
        }
        internal static string Escape(string name)
        {
            var sb=new System.Text.StringBuilder();
            foreach(var ch in (name??"").Replace("\r"," ").Replace("\n"," ")){if("\\*_~`|>#[]()@".IndexOf(ch)>=0)sb.Append('\\');sb.Append(ch);}
            return sb.Length==0?"Someone":sb.ToString();
        }
        internal static string Duration(int seconds){return seconds>=60?(seconds/60)+"m "+(seconds%60)+"s":seconds+"s";}
        internal static string Started(string player,int difficulty,bool practice=false)
        {
            return "\u2694\uFE0F **"+Escape(player)+"** has entered the Hearthring and challenged the Shade (level "+ArenaLevels.Label(difficulty)+(practice?", practice run, no loot":"")+").";
        }
        internal static string Ended(string player,string result,string reason,int seconds,int shadeHp,int playerHp,int hitsOnShade,int hitsOnPlayer,bool practice=false)
        {
            if(practice&&result=="won")return "\uD83C\uDFC6 **"+Escape(player)+"** **defeated the Shade** again in "+Duration(seconds)+", with "+playerHp+"% health left (practice run, no loot).";
            string who="**"+Escape(player)+"**",time=Duration(seconds);
            switch(result)
            {
                case "won":return "\uD83C\uDFC6 "+who+" **defeated the Shade** in "+time+", with "+playerHp+"% health left ("+hitsOnShade+" hits landed, took "+hitsOnPlayer+").";
                case "lost":return "\uD83D\uDC80 The Shade **defeated** "+who+" after "+time+". The Shade had "+shadeHp+"% health left.";
                case "left":return "\uD83D\uDEAA "+who+" left the Hearthring mid-duel after "+time+". The Shade had "+shadeHp+"% health left.";
                default:return "\u23F9\uFE0F The duel against "+who+" was stopped after "+time+" ("+(string.IsNullOrEmpty(reason)?"no reason given":reason)+"). No win or loss counted.";
            }
        }
        internal static void Post(string text)
        {
            var url=Webhook();if(url==null)return;
            Send(url,Newtonsoft.Json.JsonConvert.SerializeObject(new System.Collections.Generic.Dictionary<string,string>{{"content",text}}),null);
        }
        static void Send(string url,string body,string auth)
        {
            // Off the game thread: a slow or unreachable bot must never stall the server.
            System.Threading.ThreadPool.QueueUserWorkItem(_=>
            {
                for(int attempt=1;attempt<=3;attempt++)
                {
                    try
                    {
                        var req=(System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
                        req.Method="POST";req.ContentType="application/json";if(auth!=null)req.Headers["Authorization"]=auth;req.Timeout=8000;req.ReadWriteTimeout=8000;
                        var bytes=System.Text.Encoding.UTF8.GetBytes(body);req.ContentLength=bytes.Length;
                        using(var s=req.GetRequestStream())s.Write(bytes,0,bytes.Length);
                        using(var r=(System.Net.HttpWebResponse)req.GetResponse()){}
                        Core.Log("ARENA_DISCORD_POSTED");return;
                    }
                    catch(System.Net.WebException e)
                    {
                        var code=e.Response is System.Net.HttpWebResponse h?(int)h.StatusCode:0;
                        // 401/404: wrong address; retrying will not help.
                        if(code==401||code==404||attempt==3){Core.Warn("ARENA_DISCORD_FAILED "+(code>0?"HTTP "+code:e.Status.ToString()));return;}
                    }
                    catch(Exception e){Core.Warn("ARENA_DISCORD_FAILED "+e.GetType().Name);return;}
                    System.Threading.Thread.Sleep(3000*attempt);
                }
            });
        }
    }
}

using System;
using System.IO;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace ShadeDuelistMod
{
    // Account IDs are stable across reconnects and display-name changes.
    internal sealed class TrialLedger
    {
        internal const long Week=7L*24*60*60*TimeSpan.TicksPerSecond;
        readonly string file;
        sealed class Book
        {
            public Dictionary<int,long> expires = new Dictionary<int,long>();
            public HashSet<int> pending = new HashSet<int>();
            // 0.4.9: the level each saved win was fought at (missing = 3, the only level before 0.4.9).
            public Dictionary<int,int> tier = new Dictionary<int,int>();
        }
        readonly Book book;
        Dictionary<int,long> expires=>book.expires;
        internal bool Pending(int id)=>book.pending.Contains(id);
        // The level stays on file (a failed save rolls Delivered back with Defer); the next win overwrites it.
        internal void Delivered(int id)=>book.pending.Remove(id);
        internal int Tier(int id){int l;return book.tier!=null&&book.tier.TryGetValue(id,out l)&&ArenaLevels.Valid(l)?l:ArenaLevels.Default;}
        internal void Defer(int id){if(expires.ContainsKey(id))book.pending.Add(id);}
        internal TrialLedger(string file)
        {
            this.file=file;
            book=File.Exists(file)?JsonConvert.DeserializeObject<Book>(File.ReadAllText(file)):new Book();
            if(book!=null&&book.tier==null)book.tier=new Dictionary<int,int>();
            if(book==null||book.expires==null||book.pending==null)throw new InvalidDataException("Empty winner file.");
            foreach(var id in book.pending)if(!expires.ContainsKey(id))throw new InvalidDataException("Orphaned reward.");
            foreach(var entry in expires) if(entry.Key==0||entry.Value<0||entry.Value>DateTime.MaxValue.Ticks)
                throw new InvalidDataException("Invalid winner expiry.");
        }
        internal TimeSpan Remaining(int id,DateTime now)
        {
            long end;
            return expires.TryGetValue(id,out end)?TimeSpan.FromTicks(Math.Max(0,end-now.ToUniversalTime().Ticks)):TimeSpan.Zero;
        }
        internal bool Record(int id,DateTime victory,int level=ArenaLevels.Default)
        {
            if(id==0)throw new ArgumentException("Missing account.");
            if(Remaining(id,victory)>TimeSpan.Zero)return false;
            expires[id]=checked(victory.ToUniversalTime().Ticks+Week);
            book.pending.Add(id);book.tier[id]=level;
            return true;
        }
        internal void Save()
        {
            ShadeFiles.WriteAtomic(file,JsonConvert.SerializeObject(book,Formatting.Indented));
        }
    }
}
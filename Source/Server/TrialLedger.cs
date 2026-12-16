using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ShadeDuelistMod
{
    // Who has won, per difficulty level. Each level has its own 7-day loot wait: a win at level I never
    // holds back loot at level V. Account IDs are stable across reconnects and display-name changes.
    internal sealed class TrialLedger
    {
        internal const long Week=7L*24*60*60*TimeSpan.TicksPerSecond;
        internal const int Format=2;
        readonly string file;
        sealed class Book
        {
            public int version = Format;
            // account -> when the wait ends at each level (index 0 = level I; 0 = no wait).
            public Dictionary<int,long[]> expires = new Dictionary<int,long[]>();
            // account -> levels won whose chests were never handed out.
            public Dictionary<int,List<int>> pending = new Dictionary<int,List<int>>();
        }
        readonly Book book;
        // Set when this load archived an older winner file and started fresh.
        internal readonly string ArchivedTo;

        internal TrialLedger(string file)
        {
            this.file=file;
            if(!File.Exists(file)){book=new Book();return;}
            var text=File.ReadAllText(file);
            var version=(int?)JObject.Parse(text)["version"]??1;
            if(version!=Format)
            {
                // Winner files from before per-level waits (0.4.10 and older) are set aside, not converted:
                // every player starts fresh.
                ArchivedTo=file+".before-per-level-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
                File.Move(file,ArchivedTo);
                book=new Book();
                return;
            }
            book=JsonConvert.DeserializeObject<Book>(text);
            if(book==null||book.expires==null||book.pending==null)throw new InvalidDataException("Empty winner file.");
            foreach(var entry in book.expires)
                if(entry.Key==0||entry.Value==null||entry.Value.Length!=ArenaLevels.Count||entry.Value.Any(t=>t<0||t>DateTime.MaxValue.Ticks))
                    throw new InvalidDataException("Invalid winner expiry.");
            foreach(var entry in book.pending)
                if(entry.Value==null||entry.Value.Any(l=>!ArenaLevels.Valid(l)||Ends(entry.Key,l)==0))throw new InvalidDataException("Orphaned reward.");
        }

        long Ends(int id,int level){long[] e;return ArenaLevels.Valid(level)&&book.expires.TryGetValue(id,out e)?e[level-1]:0;}

        internal TimeSpan Remaining(int id,int level,DateTime now)
        {
            long end=Ends(id,level);
            return end>0?TimeSpan.FromTicks(Math.Max(0,end-now.ToUniversalTime().Ticks)):TimeSpan.Zero;
        }
        internal bool Pending(int id){List<int> l;return book.pending.TryGetValue(id,out l)&&l.Count>0;}
        // The highest level still owed, 0 when nothing is.
        internal int PendingLevel(int id){List<int> l;return book.pending.TryGetValue(id,out l)&&l.Count>0?l.Max():0;}
        internal void Delivered(int id,int level)
        {
            List<int> l;if(!book.pending.TryGetValue(id,out l))return;
            l.Remove(level);if(l.Count==0)book.pending.Remove(id);
        }
        // Rolls back Delivered when the save after it failed.
        internal void Defer(int id,int level)
        {
            if(Ends(id,level)==0)return;
            List<int> l;if(!book.pending.TryGetValue(id,out l))book.pending[id]=l=new List<int>();
            if(!l.Contains(level))l.Add(level);
        }
        internal bool Record(int id,DateTime victory,int level)
        {
            if(id==0)throw new ArgumentException("Missing account.");
            if(!ArenaLevels.Valid(level))throw new ArgumentException("Unknown level.");
            if(Remaining(id,level,victory)>TimeSpan.Zero)return false;
            long[] e;if(!book.expires.TryGetValue(id,out e))book.expires[id]=e=new long[ArenaLevels.Count];
            e[level-1]=checked(victory.ToUniversalTime().Ticks+Week);
            Defer(id,level);
            return true;
        }
        internal int Winners=>book.expires.Count;
        internal void Save()
        {
            ShadeFiles.WriteAtomic(file,JsonConvert.SerializeObject(book,Formatting.Indented));
        }
    }
}

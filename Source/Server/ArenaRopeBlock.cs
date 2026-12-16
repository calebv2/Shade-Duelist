using System;
using System.Linq;
using Alta.Networking;
using HarmonyLib;
using UnityEngine;

namespace ShadeDuelistMod
{
    // No rope arrows in the Hearthring. The Zipline Arrow mod (when the server runs it) strings a rope between two
    // stuck arrows; a contestant could hang from one above the ring, out of the Shade's reach. Its server refuses
    // here: a first arrow stuck anywhere in the hall or a viewing booth never loads a rope, and a rope with either
    // end in there is never strung. Nothing changes outside the hall, and nothing happens without that mod.
    internal static class ArenaRopeBlock
    {
        static bool installed;
        static System.Reflection.MethodInfo cut;
        static float nextTry;
        static int tries;

        // Called every server update until the patches are in (the other mod may load after this one).
        internal static void TryInstall(HarmonyLib.Harmony harmony)
        {
            if(installed||tries>=10||Time.unscaledTime<nextTry)return;
            tries++;nextTry=Time.unscaledTime+3;
            try
            {
                var zip=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("ZiplineArrow.ZipServer",false)).FirstOrDefault(t=>t!=null);
                if(zip==null){if(tries==10)Core.Log("ARENA_ROPE no Zipline Arrow mod on this server; nothing to block.");return;}
                var wait=AccessTools.Method(zip,"StartWaiting");
                var link=AccessTools.Method(zip,"Link");
                cut=AccessTools.Method(zip,"Cut");
                if(wait==null||link==null||cut==null){Core.Warn("ARENA_ROPE Zipline Arrow changed; rope arrows are NOT blocked in the Hearthring.");tries=10;return;}
                harmony.Patch(wait,prefix:new HarmonyMethod(typeof(ArenaRopeBlock),nameof(WaitPrefix)));
                harmony.Patch(link,prefix:new HarmonyMethod(typeof(ArenaRopeBlock),nameof(LinkPrefix)));
                installed=true;
                Core.Log("ARENA_ROPE rope arrows are blocked inside the Hearthring.");
            }
            catch(Exception e){Core.Warn("ARENA_ROPE could not hook Zipline Arrow: "+e.Message);tries=10;}
        }

        static bool Blocked(Vector3 at)
        {
            var trial=Core.Instance!=null?Core.Instance.Trial:null;
            return trial!=null&&trial.HoldsRope(at);
        }

        static void Refuse(object anchor,Player archer,Vector3 at)
        {
            try{cut.Invoke(null,new[]{anchor,(object)"the Hearthring blocks rope arrows"});}
            catch(Exception e){Core.Warn("ARENA_ROPE cut failed: "+e.Message);}
            string who=archer!=null&&archer.UserInfo!=null?archer.UserInfo.Username:"?";
            Core.Log("ARENA_ROPE_BLOCKED "+who+" at "+at.ToString("F1"));
            var trial=Core.Instance!=null?Core.Instance.Trial:null;
            if(trial!=null&&archer!=null)trial.TellRope(archer);
        }

        // A first rope arrow stuck in the hall: no rope is loaded.
        static bool WaitPrefix(object anchor,Player archer,Vector3 at)
        {
            try{if(!Blocked(at))return true;Refuse(anchor,archer,at);return false;}
            catch(Exception e){Core.Warn("ARENA_ROPE "+e.Message);return true;}
        }

        // Either end of a rope in the hall: the rope is never strung.
        static bool LinkPrefix(object anchor,Vector3 a,Vector3 b,Player archer)
        {
            try{if(!Blocked(a)&&!Blocked(b))return true;Refuse(anchor,archer,Blocked(a)?a:b);return false;}
            catch(Exception e){Core.Warn("ARENA_ROPE "+e.Message);return true;}
        }
    }
}

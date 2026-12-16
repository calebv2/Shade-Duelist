using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Alta.Networking;
using UnityEngine;

namespace ShadeDuelistMod
{
    // No pets in the Hearthring. The Pet Companion mod (Pet.Server.dll) is optional and has no public API,
    // so this reaches its own "dismiss to storage" by reflection: the same thing the player's Dismiss
    // button does. Nothing is destroyed; the owner summons the pet again outside. A pet brought in or
    // summoned inside (ring, rooms or viewing booths) is sent back within about a second.
    internal static class ArenaPets
    {
        const BindingFlags Any=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
        static object lifecycle;static MethodInfo dismiss;static IDictionary active;
        static float nextBind;static bool warned;
        static readonly Dictionary<int,float> nextTry=new Dictionary<int,float>();

        static bool Bind(float now)
        {
            if(lifecycle!=null)return true;
            if(now<nextBind)return false;
            nextBind=now+10;
            try
            {
                Type core=null;
                foreach(var a in AppDomain.CurrentDomain.GetAssemblies()){core=a.GetType("PetVendorDiagnostics.Core",false);if(core!=null)break;}
                if(core==null)return false;                       // pet mod not installed
                var inst=core.GetField("Instance",Any)?.GetValue(null);
                if(inst==null)return false;                       // not started yet
                var life=core.GetField("lifecycle",Any)?.GetValue(inst);
                var m=life?.GetType().GetMethod("Dismiss",Any,null,new[]{typeof(string)},null);
                var map=life?.GetType().GetField("activePets",Any)?.GetValue(life) as IDictionary;
                if(m==null||map==null)throw new MissingMemberException("Pet Companion changed: Dismiss or activePets not found.");
                dismiss=m;active=map;lifecycle=life;
                Core.Log("ARENA_PETS bound to Pet Companion");
                return true;
            }
            catch(Exception e)
            {
                if(!warned){warned=true;Core.Warn("ARENA_PETS unavailable: "+e.Message);}
                nextBind=now+300;return false;
            }
        }
        // True when this player had a pet out and it was sent to storage.
        internal static bool SendHome(Player p,float now)
        {
            if(p==null||p.UserInfo==null||!Bind(now))return false;
            int id=p.UserInfo.Identifier;float wait;
            if(nextTry.TryGetValue(id,out wait)&&now<wait)return false;
            try
            {
                string owner=id.ToString();
                if(!active.Contains(owner)||!(active[owner] as UnityEngine.Object))return false;
                nextTry[id]=now+3;
                var result=dismiss.Invoke(lifecycle,new object[]{owner}) as string;
                Core.Log("ARENA_PETS dismissed pet of "+id+": "+result);
                return true;
            }
            catch(Exception e)
            {
                nextTry[id]=now+10;
                if(!warned){warned=true;Core.Warn("ARENA_PETS dismiss failed: "+(e.InnerException??e).Message);}
                return false;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Alta.Intelligence;
using Alta.Networking;
using HarmonyLib;
using UnityEngine;

namespace ShadeDuelistMod {
 // Every body any Shade has been given this session. Only the current body of
 // each Shade may stay in the world: one the server lost track of would be a
 // frozen, T-posed ghost for players, so it is removed.
 internal static class ShadeBodies {
  sealed class Body {internal NetworkEntity Root;internal PlayerLikeSpectralGhost Ghost;internal uint Id;internal int Post;}
  static readonly List<Body> all=new List<Body>();
  static readonly System.Reflection.FieldInfo AgentEnabled=AccessTools.Field(typeof(Agent),"isEnabled");
  static readonly CultureInfo Inv=CultureInfo.InvariantCulture;

  internal static void Track(NetworkEntity root,PlayerLikeSpectralGhost ghost,int post){
   var b=new Body{Root=root,Ghost=ghost,Id=ghost!=null&&ghost.Entity!=null?ghost.Entity.Identifier:0u,Post=post};all.Add(b);
   if(root!=null)root.DestroyedByScene+=(e,unload)=>Core.Log("SHADE_BODY_DESTROYED post="+b.Post+" id="+b.Id+" part=root unload="+unload);
  }
  static bool Alive(NetworkEntity e){return e!=null&&!e.IsBeingDestroyed;}

  // Removes every tracked body that is not one of the current ones.
  internal static int Sweep(ICollection<NetworkEntity> current,string why){
   int removed=0;
   for(int i=all.Count-1;i>=0;i--){
    var b=all[i];
    if(b.Root!=null&&current.Contains(b.Root))continue;
    bool root=Alive(b.Root),ghost=b.Ghost!=null&&Alive(b.Ghost.Entity);
    if(!root&&!ghost){all.RemoveAt(i);continue;}
    try{
     if(ghost&&b.Ghost.Entity!=b.Root)b.Ghost.Entity.SceneDestroy();
     if(root)b.Root.SceneDestroy();
     removed++;Core.Log("SHADE_ORPHAN_REMOVED post="+b.Post+" id="+b.Id+" reason="+why);
    }catch(Exception e){Core.Warn("SHADE_ORPHAN_REMOVE_FAILED id="+b.Id+" "+e.Message);}
    all.RemoveAt(i);
   }
   return removed;
  }

  static bool IsOtherModWorker(Component c){
   return c.GetComponentsInParent<MonoBehaviour>(true).Any(m=>m!=null&&(m.GetType().Name=="RepairClone"||m.GetType().Name=="VendorClone"));
  }
  static bool BrainOn(Agent a){try{return AgentEnabled==null||(bool)AgentEnabled.GetValue(a);}catch{return true;}}

  // Console: every spectral ghost on the server; with clear, remove frozen
  // ones (brain off) that are not a Shade, the Traveling Vendor or a RepairShop worker.
  internal static string List(ICollection<NetworkEntity> current,bool clear){
   var sb=new StringBuilder();int n=0,removed=0;
   foreach(var g in UnityEngine.Object.FindObjectsOfType<PlayerLikeSpectralGhost>()){
    if(g==null||g.Entity==null)continue;n++;
    var root=g.Entity.PrefabRoot??g.Entity;
    bool shade=current.Contains(root)||g.GetComponentInParent<ShadeClone>()!=null,other=IsOtherModWorker(g),awake=BrainOn(g);
    string kind=shade?"Shade":other?"vendor / repair worker":awake?"wild ghost (brain on)":"FROZEN (brain off)";
    var p=g.transform.position;
    sb.AppendLine("  #"+g.Entity.Identifier+" "+kind+" at ("+p.x.ToString("0",Inv)+", "+p.y.ToString("0",Inv)+", "+p.z.ToString("0",Inv)+")");
    if(clear&&!shade&&!other&&!awake){try{if(Alive(g.Entity)&&g.Entity!=root)g.Entity.SceneDestroy();if(Alive(root))root.SceneDestroy();removed++;}catch{}}
   }
   if(clear)Core.Log("SHADE_GHOSTS_CLEARED removed="+removed);
   return n+" spectral ghost(s) on the server"+(clear?", removed "+removed+" frozen one(s)":"")+":\n"+sb;
  }
 }
}

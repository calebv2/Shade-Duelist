using System.Collections.Generic;
using Alta.Intelligence;
using Alta.Networking;
using UnityEngine;

namespace ShadeDuelistMod {
 // Applies the latest server state to each Shade's body once its network
 // entity has streamed in: pins it to his motion and drives his animation.
 internal static class ShadeView {
  sealed class Entry {internal ShadeState State;internal float Seen;internal bool Fresh;internal ShadeAnimator Animator;internal float NextLookup;}
  static readonly Dictionary<uint,Entry> entries=new Dictionary<uint,Entry>();
  static object server;
  // What each Shade holds, by the id the server gives that pair.
  internal sealed class Gear {internal GearSpec Sword,Shield;internal string Armor;}
  static readonly Dictionary<uint,Gear> gear=new Dictionary<uint,Gear>();
  internal static void ReceiveGear(uint hash,GearSpec sword,GearSpec shield,string armor){Clear();if(gear.Count>32)gear.Clear();gear[hash]=new Gear{Sword=sword,Shield=shield,Armor=armor??""};}
  internal static bool TryGear(uint hash,out Gear g){return gear.TryGetValue(hash,out g);}

  static void Clear(){if(ReferenceEquals(server,JoinedServerInfo.Current))return;server=JoinedServerInfo.Current;entries.Clear();gear.Clear();}
  internal static bool AnyActive {get{return entries.Count>0;}}
  internal static void Receive(ShadeState state){
   Clear();Entry e;if(!entries.TryGetValue(state.Id,out e))entries[state.Id]=e=new Entry();
   if(e.State!=null&&(int)(state.Seq-e.State.Seq)<0)return;
   e.State=state;e.Seen=Time.unscaledTime;e.Fresh=true;
   if(e.Animator!=null&&e.Animator.isActiveAndEnabled){e.Animator.SetState(state);e.Fresh=false;}
  }
  // The server removed him (vanish), or we stopped hearing about him (out of range: just let go).
  internal static void Gone(uint id){Drop(id,true);}
  static void Drop(uint id,bool vanish){
   Entry e;if(!entries.TryGetValue(id,out e))return;
   if(e.Animator!=null)e.Animator.Release(vanish);
   entries.Remove(id);
  }
  internal static void Update(){
   Clear();if(entries.Count==0)return;float now=Time.unscaledTime;
   List<uint> stale=null;foreach(var p in entries)if(now-p.Value.Seen>20f)(stale??(stale=new List<uint>())).Add(p.Key);
   if(stale!=null)foreach(var id in stale)Drop(id,false);
   // Bind each Shade's body by its entity id once it has streamed in (no scene-wide scans).
   foreach(var p in entries){
    var e=p.Value;
    if(e.Animator!=null&&e.Animator.isActiveAndEnabled&&e.Animator.Id==p.Key)continue;
    if(now<e.NextLookup)continue;e.NextLookup=now+(e.Fresh?.25f:1f);
    var ghost=Find(p.Key);if(ghost==null)continue;
    var root=ghost.Entity.PrefabRoot??ghost.Entity;if(root==null||!root.gameObject.activeInHierarchy)continue;
    var pin=root.GetComponent<ShadePin>()??root.gameObject.AddComponent<ShadePin>();pin.Bind(ghost);
    var animator=root.GetComponent<ShadeAnimator>()??root.gameObject.AddComponent<ShadeAnimator>();
    if(!animator.enabled)animator.enabled=true;
    animator.Initialize(ghost,pin);
    e.Animator=animator;
    if(e.State!=null){animator.SetState(e.State);e.Fresh=false;}
   }
  }
  static PlayerLikeSpectralGhost Find(uint id){
   try{
    var scene=NetworkSceneManager.Current;if(scene==null)return null;
    var entity=scene.GetEntity(id);if(entity==null)return null;
    var root=entity.PrefabRoot??entity;
    var ghost=root.GetComponentInChildren<PlayerLikeSpectralGhost>(true);
    return ghost!=null&&ghost.Entity!=null&&ghost.Entity.Identifier==id?ghost:null;
   }catch{return null;}
  }
 }
}

using System;
using System.Collections.Generic;
using System.Reflection;
using Alta.Impact;
using Alta.Intelligence;
using Alta.Networking;
using HarmonyLib;

namespace ShadeDuelistMod {
 // A Shade's native health never changes: every impact on his body is handed
 // to his ShadeUnit, which keeps its own health, poise and reactions. Native
 // knockback, cracking, death and mob targeting are switched off for him only;
 // other ghosts sharing the prefab are untouched.
 internal static class ShadeHealth {
  sealed class Registration {
   internal ShadeClone Owner;internal PlayerLikeSpectralGhost Ghost;internal NetworkEntity Root;internal HealthObject Health;internal bool Restoring;
   internal bool Live {get{return Owner!=null&&Ghost!=null&&Root!=null&&!Root.IsBeingDestroyed;}}
  }
  static readonly Dictionary<HealthObject,Registration> health=new Dictionary<HealthObject,Registration>();
  static readonly Dictionary<Agent,Registration> agents=new Dictionary<Agent,Registration>();

  internal static void Install(HarmonyLib.Harmony harmony){
   Patch(harmony,AccessTools.DeclaredMethod(typeof(HealthObject),"DetectImpact"),"DetectImpactPrefix");
   Patch(harmony,AccessTools.DeclaredMethod(typeof(HealthObject),"ReceiveDamage"),"HealthPrefix");
   Patch(harmony,AccessTools.DeclaredMethod(typeof(HealthObject),"Die"),"HealthPrefix");
   Patch(harmony,AccessTools.DeclaredMethod(typeof(HealthObject),"OnKilled"),"HealthPrefix");
   Patch(harmony,AccessTools.DeclaredMethod(typeof(HealthObject),"HandleObjectReachedZeroHealth"),"HealthPrefix");
   Patch(harmony,AccessTools.DeclaredMethod(typeof(HealthObject),"StatChanged"),"StatChangedPrefix");
   Patch(harmony,AccessTools.PropertySetter(typeof(HealthObject),"Health"),"SetHealthPrefix");
   Patch(harmony,AccessTools.DeclaredMethod(typeof(Agent),"HealthChanged"),"AgentPrefix");
   Patch(harmony,AccessTools.DeclaredMethod(typeof(Phantom),"KnockBack",new[]{typeof(ImpactHitWithTool)}),"AgentPrefix");
   Patch(harmony,AccessTools.DeclaredMethod(typeof(Phantom),"Crack"),"AgentPrefix");
   Patch(harmony,AccessTools.DeclaredMethod(typeof(Agent),"AddTarget",new[]{typeof(ITarget)}),"AddTargetPrefix");
   for(Type type=typeof(PlayerLikeSpectralGhost);type!=null&&typeof(UnityEngine.Component).IsAssignableFrom(type);type=type.BaseType){
    var killed=AccessTools.DeclaredMethod(type,"Killed",new[]{typeof(HealthObject)});
    if(killed!=null)Patch(harmony,killed,"AgentPrefix");
   }
  }
  static void Patch(HarmonyLib.Harmony harmony,MethodInfo method,string prefix){
   if(method==null){Core.Warn("SHADE_HEALTH_PATCH_MISSING "+prefix);return;}
   harmony.Patch(method,prefix:new HarmonyMethod(typeof(ShadeHealth),prefix));
  }
  internal static bool Register(ShadeClone owner,PlayerLikeSpectralGhost ghost,NetworkEntity root){
   if(!NetworkSceneManager.IsServer||owner==null||ghost==null||ghost.HealthObject==null||root==null)return false;
   Unregister(owner);
   var r=new Registration{Owner=owner,Ghost=ghost,Root=root,Health=ghost.HealthObject};
   health[r.Health]=r;agents[ghost]=r;
   return true;// a brand-new body is nobody's target yet, and AddTargetPrefix keeps it that way
  }
  internal static void Unregister(ShadeClone owner){
   var remove=new List<HealthObject>();
   foreach(var e in health)if(e.Value.Owner==owner)remove.Add(e.Key);
   foreach(var key in remove){Registration r;if(health.TryGetValue(key,out r))agents.Remove(r.Ghost);health.Remove(key);}
  }
  static bool IsShadeTarget(ITarget target){
   if(target==null||agents.Count==0)return false;
   var agent=target as Agent;Registration r;
   if(agent!=null&&agents.TryGetValue(agent,out r))return r.Live;
   var component=target as UnityEngine.Component;if(component==null)return false;
   try{foreach(var e in agents)if(e.Value.Live&&component.transform.IsChildOf(e.Value.Root.transform))return true;}catch{}
   return false;
  }
  static bool AddTargetPrefix(Agent __instance,ITarget __0,ref bool __result){
   if(!NetworkSceneManager.IsServer||!IsShadeTarget(__0))return true;
   __result=false;return false;
  }
  static void DropFromAllMobs(Registration r){
   try{
    var mine=new List<ITarget>();foreach(var t in r.Root.GetComponentsInChildren<ITarget>(true))if(t!=null)mine.Add(t);
    foreach(var mob in UnityEngine.Object.FindObjectsOfType<Agent>()){if(mob==null||mob==r.Ghost)continue;foreach(var t in mine)mob.RemoveTarget(t);}
   }catch(Exception e){Core.Warn("SHADE_MOB_FORGET "+e.Message);}
  }
  static Registration Protected(HealthObject instance){Registration r;return NetworkSceneManager.IsServer&&instance!=null&&health.TryGetValue(instance,out r)&&r.Live?r:null;}
  static bool DetectImpactPrefix(HealthObject __instance,ImpactHit __0){
   var r=Protected(__instance);if(r==null)return true;
   try{if(r.Owner.Unit!=null&&__0!=null)r.Owner.Unit.OnStruck(__0);}
   catch(Exception e){Core.Warn("SHADE_STRUCK_FAILED "+e);}
   return false;
  }
  static bool HealthPrefix(HealthObject __instance){return Protected(__instance)==null;}
  static bool AgentPrefix(UnityEngine.Component __instance){
   Registration r;var agent=__instance as Agent;
   return !NetworkSceneManager.IsServer||agent==null||!agents.TryGetValue(agent,out r)||!r.Live;
  }
  static bool SetHealthPrefix(HealthObject __instance,float __0){
   var r=Protected(__instance);
   return r==null||r.Restoring||(!float.IsNaN(__0)&&!float.IsInfinity(__0)&&__0>=__instance.Health);
  }
  static bool StatChangedPrefix(HealthObject __instance){
   var r=Protected(__instance);if(r==null)return true;if(r.Restoring)return false;
   if(__instance.Health<__instance.MaxHealth||float.IsNaN(__instance.Health)){r.Restoring=true;try{__instance.Health=__instance.MaxHealth;}finally{r.Restoring=false;}}
   return false;
  }
 }
}

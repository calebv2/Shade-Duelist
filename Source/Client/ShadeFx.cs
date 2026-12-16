using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ShadeDuelistMod {
 // The game's own pooled effects and sound sets, looked up by name (with ';'
 // fallbacks) the same way ShieldShrine does, plus the cue and event table
 // for the Shade's moves.
 internal static class ShadeFx {
  static Dictionary<string,PooledObjectDefinition> effectIndex;static Dictionary<string,SoundEffectSet> soundIndex;
  static float effectIndexAt=-1000,soundIndexAt=-1000;
  static readonly Dictionary<string,PooledObjectDefinition> effects=new Dictionary<string,PooledObjectDefinition>();
  static readonly Dictionary<string,SoundEffectSet> sounds=new Dictionary<string,SoundEffectSet>();
  static readonly Dictionary<string,float> misses=new Dictionary<string,float>();
  static readonly HashSet<string> warned=new HashSet<string>();
  static Material additive,flat;
  const float Rescan=180f;

  internal static void Update(){}

  internal static void Effect(string names,Vector3 at,Quaternion rotation){
   try{var def=FindEffect(names);if(def!=null)def.Get(at,rotation);}catch(Exception e){Warn("effect "+names,e.Message);}
  }
  internal static void Sound(string names,Vector3 at){
   try{var set=FindSound(names);if(set!=null)set.PlayAtPosition(at);}catch(Exception e){Warn("sound "+names,e.Message);}
  }
  // Resolving an old SoundEffect enum logs a warning every time: resolve each once.
  static readonly Dictionary<SoundEffect,SoundEffectSet> resolved=new Dictionary<SoundEffect,SoundEffectSet>();
  internal static void Sound(SoundEffect effect,Vector3 at,GameObject context){
   try{
    SoundEffectSet set;
    if(!resolved.TryGetValue(effect,out set)||set==null){set=effect.Resolve(context);if(set!=null)resolved[effect]=set;}
    if(set!=null)set.PlayAtPosition(at);
   }catch(Exception e){Warn("sound "+effect,e.Message);}
  }
  static IEnumerable<string> Names(string list){foreach(var s in (list??"").Split(';')){var t=s.Trim();if(t.Length>0)yield return t;}}
  static PooledObjectDefinition FindEffect(string names){
   PooledObjectDefinition hit;if(effects.TryGetValue(names,out hit)&&hit!=null)return hit;
   float retry;if(misses.TryGetValue("e:"+names,out retry)&&Time.unscaledTime<retry)return null;
   if(effectIndex==null||Time.unscaledTime-effectIndexAt>Rescan){
    effectIndex=new Dictionary<string,PooledObjectDefinition>();
    foreach(var def in Resources.FindObjectsOfTypeAll<PooledObjectDefinition>()){
     if(def==null)continue;if(!string.IsNullOrEmpty(def.name)&&!effectIndex.ContainsKey(def.name))effectIndex[def.name]=def;
     var prefab=def.Prefab;if(prefab!=null&&!string.IsNullOrEmpty(prefab.name)&&!effectIndex.ContainsKey(prefab.name))effectIndex[prefab.name]=def;
    }
    effectIndexAt=Time.unscaledTime;
   }
   foreach(var n in Names(names)){PooledObjectDefinition def;if(effectIndex.TryGetValue(n,out def)&&def!=null){effects[names]=def;return def;}}
   misses["e:"+names]=Time.unscaledTime+Rescan;if(warned.Add("e:"+names))Core.Warn("SHADE_FX_MISSING effect "+names);
   return null;
  }
  static SoundEffectSet FindSound(string names){
   SoundEffectSet hit;if(sounds.TryGetValue(names,out hit)&&hit!=null)return hit;
   float retry;if(misses.TryGetValue("s:"+names,out retry)&&Time.unscaledTime<retry)return null;
   if(soundIndex==null||Time.unscaledTime-soundIndexAt>Rescan){
    soundIndex=new Dictionary<string,SoundEffectSet>();
    foreach(var set in Resources.FindObjectsOfTypeAll<SoundEffectSet>())if(set!=null&&!string.IsNullOrEmpty(set.name)&&!soundIndex.ContainsKey(set.name))soundIndex[set.name]=set;
    soundIndexAt=Time.unscaledTime;
   }
   foreach(var n in Names(names)){SoundEffectSet set;if(soundIndex.TryGetValue(n,out set)&&set!=null){sounds[names]=set;return set;}}
   misses["s:"+names]=Time.unscaledTime+Rescan;if(warned.Add("s:"+names))Core.Warn("SHADE_FX_MISSING sound "+names);
   return null;
  }
  static void Warn(string what,string why){if(warned.Add("x:"+what))Core.Warn("SHADE_FX_FAILED "+what+": "+why);}

  // Unlit materials: additive glow (trails, afterimages) and flat colour (eyes, fallbacks).
  internal static Material Additive(){
   if(additive!=null)return additive;
   var shader=Shader.Find("Sprites/Default")??Shader.Find("UI/Default");if(shader==null)return null;
   additive=new Material(shader){name="Shade glow",color=Color.white};
   if(additive.HasProperty("_SrcBlend")){additive.SetInt("_SrcBlend",(int)BlendMode.SrcAlpha);additive.SetInt("_DstBlend",(int)BlendMode.One);additive.SetInt("_Cull",0);additive.SetInt("_ZWrite",0);}
   additive.renderQueue=3100;
   return additive;
  }
  internal static Material Flat(Color color){
   if(flat==null){var shader=Shader.Find("Sprites/Default")??Shader.Find("UI/Default");if(shader==null)return null;flat=new Material(shader){name="Shade flat"};}
   var m=new Material(flat){color=color};return m;
  }

  // ---------------------------------------------------------------- the Shade's table
  internal static void Cue(Cue cue,Vector3 at,GameObject context){
   switch(cue){
    case ShadeDuelistMod.Cue.Whoosh:Sound(SoundEffect.ArrowWoosh,at+Vector3.up*1.3f,context);break;
    case ShadeDuelistMod.Cue.HeavyWhoosh:Sound("Cross Slash Start",at+Vector3.up*1.4f);Sound(SoundEffect.ArrowWoosh,at+Vector3.up*1.4f,context);break;
    case ShadeDuelistMod.Cue.Dust:Effect("GroundHitPuff;Digging Dirt Smoke Puff Effect",at+Vector3.up*.05f,Quaternion.identity);Sound("Digging DirtFall Sound Set",at);break;
    case ShadeDuelistMod.Cue.Slam:break;// the server's Slam event plays it
    case ShadeDuelistMod.Cue.Alert:Sound("Phantom Alert Sounds",at+Vector3.up*1.6f);break;
    case ShadeDuelistMod.Cue.Materialize:Sound("Phantom Materialize Sounds",at+Vector3.up);Effect("Position Restriction AppearDisappear Smoke;Large Smoke Puff",at+Vector3.up*.3f,Quaternion.identity);break;
    case ShadeDuelistMod.Cue.Dematerialize:Sound("Phantom Dematerialize Sounds",at+Vector3.up);Effect("GroundPuffSmall",at+Vector3.up*.2f,Quaternion.identity);break;
    case ShadeDuelistMod.Cue.DropSword:Sound(SoundEffect.ObjectCollision,at,context);break;
    case ShadeDuelistMod.Cue.Grunt:Sound("Phantom Idle Aggro",at+Vector3.up*1.6f);break;
    case ShadeDuelistMod.Cue.Charge:Sound("Power Strike Start Sounds",at+Vector3.up*1.4f);break;
    case ShadeDuelistMod.Cue.Shockwave:Sound("Shockwave Sounds",at);break;
   }
  }
  internal static void Event(ShadeEvent e,Vector3 at,Vector3 body,GameObject context){
   var face=Quaternion.LookRotation(ShadeMath.SafeNormal(at-body,Vector3.forward));
   switch(e){
    case ShadeEvent.Hurt:Effect("Phantom Crack Effect",at,face);Effect("Combat Hit",at,face);Sound("Phantom Hit Sounds",at);break;
    case ShadeEvent.Blocked:Effect("Blocked Effect",at,face);Sound(SoundEffect.ShieldBashMetal,at,context);break;
    case ShadeEvent.Clash:Effect("Slash Hit;Blocked Effect",at,face);Sound(SoundEffect.SwordClash,at,context);break;
    case ShadeEvent.Parried:Effect("Slash Hit",at,face);Effect("Blocked Effect",at,face);Sound(SoundEffect.SwordClash,at,context);break;
    case ShadeEvent.ShieldStruck:Effect("Blocked Effect",at,face);Sound(SoundEffect.ShieldBashWood,at,context);break;
    case ShadeEvent.Struck:Effect("Slash Hit;Combat Hit",at,face);Sound(SoundEffect.Slash,at,context);break;
    case ShadeEvent.Kill:Effect("Combat Critical Hit",at,face);break;
    case ShadeEvent.Stagger:Effect("Enemy Stunned Effect",body+Vector3.up*1.9f,Quaternion.identity);Sound("Enemy Stunned Sounds",body+Vector3.up*1.6f);break;
    case ShadeEvent.GuardBreak:Effect("Blocked Effect",at,face);Effect("Combat Critical Hit",at,face);Sound("Power Strike End Sounds",at);Sound(SoundEffect.ShieldBashMetal,at,context);break;
    case ShadeEvent.Burst:ShadeBurstRing.Play(at);Effect("Shockwave Impact;Shockwave Damage Effect",at+Vector3.up*.05f,Quaternion.identity);Sound("Shockwave Sounds",at);Sound("Power Strike End Sounds",at+Vector3.up);break;
    case ShadeEvent.Slam:Effect("Shockwave Impact;Shockwave Damage Effect",at+Vector3.up*.05f,Quaternion.identity);Effect("GroundHitPuff;Large Smoke Puff",at+Vector3.up*.1f,Quaternion.identity);Sound("Turabada Ground Slam Large Sounds;Turabada Ground Slam Sounds",at);Sound("Shockwave Sounds",at);break;
   }
  }
  // He breaks apart into dark shards and dust (the native kill flash is bright gold; wrong for a shadow).
  internal static void Death(Vector3 body){Effect("Phantom Crack Effect",body+Vector3.up*1.1f,Quaternion.identity);Effect("Phantom Crack Effect",body+Vector3.up*.5f,Quaternion.identity);Effect("Large Smoke Puff",body+Vector3.up*.6f,Quaternion.identity);Sound("Phantom Death Sounds",body+Vector3.up*1.4f);}
  internal static void Vanish(Vector3 body){Effect("Position Restriction AppearDisappear Smoke;Large Smoke Puff",body+Vector3.up*.3f,Quaternion.identity);Sound("Phantom Dematerialize Sounds",body+Vector3.up);}
 }
}

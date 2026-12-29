using System.Collections.Generic;
using UnityEngine;

namespace ShadeDuelistMod {
 // What a challenger's shield is worth against his blows (0.4.17). Before this a held shield stopped every blow
 // completely and knocked him back, even while its owner kept swinging over the top of it.
 //  - Braced (not swinging): the shield stops the blow, as always.
 //  - Open (swinging or hitting him while the blow lands): part of the blow gets past, and he answers sooner.
 //  - Every blow a shield stops wears its owner's guard; it comes back with time. When it is spent the next blow
 //    breaks through in full, and he follows up at once.
 internal sealed partial class ShadeUnit {
  internal const float OpenWindow=.55f,GuardRest=.3f;
  internal sealed class ShieldGuard {internal float Load,At=-99f;}
  internal enum ShieldResult {Held,Open,Broken}
  readonly Dictionary<int,ShieldGuard> shieldGuards=new Dictionary<int,ShieldGuard>();
  // How much blocking a challenger can do before the guard breaks (light blow 1, heavy or shield blow 2, a little over half that while braced).
  internal static float GuardLimit(int difficulty){return Mathf.Lerp(7f,4f,(Mathf.Clamp(difficulty,1,5)-1)/4f);}
  // The part of a blow that gets past the shield of someone who is swinging.
  internal static float OpenPart(int difficulty){return Mathf.Lerp(.3f,.5f,(Mathf.Clamp(difficulty,1,5)-1)/4f);}
  internal static bool OpenGuard(float sinceSwing,float sinceHit){return sinceSwing>=0&&sinceSwing<OpenWindow||sinceHit>=0&&sinceHit<OpenWindow;}
  internal static ShieldResult TakeOnShield(ShieldGuard g,float now,bool heavy,bool open,float limit){
   g.Load=Mathf.Max(0,g.Load-Mathf.Max(0,now-g.At)*GuardRest);g.At=now;
   g.Load+=(heavy?2f:1f)*(open?1f:.6f);   // a braced shield wears slower
   if(g.Load>=limit){g.Load=0;return ShieldResult.Broken;}
   return open?ShieldResult.Open:ShieldResult.Held;
  }
  internal int ShieldHeld,ShieldOpen,ShieldBroken;
  ShieldResult BlockedByShield(float now,int by,PlayerController c,MoveDef d,Vector3 at){
   ShieldGuard g;if(!shieldGuards.TryGetValue(by,out g))shieldGuards[by]=g=new ShieldGuard();
   var seen=server.SeenOf(by);float hit;
   bool open=OpenGuard(seen!=null?now-seen.LastSwingAt:-1,lastStruckBy.TryGetValue(by,out hit)?now-hit:-1);
   var result=TakeOnShield(g,now,ShadeMoves.Heavy(d)||d.ShieldLive,open,GuardLimit(Post.difficulty));
   Core.Log("SHADE_BLOCKED post="+Post.id+" by="+by+" move="+d.Kind+" shield="+result.ToString().ToLowerInvariant()+" worn="+g.Load.ToString("0.0",Inv)+"/"+GuardLimit(Post.difficulty).ToString("0.0",Inv));
   lastShieldBlock=now;
   if(result==ShieldResult.Held){ShieldHeld++;Event(ShadeEvent.Blocked,at,by);return result;}
   if(result==ShieldResult.Broken){ShieldBroken++;Event(ShadeEvent.GuardBreak,at,by);HurtPlayer(c,d.Damage*4.5f,d.Hit,at,"blade "+d.Kind+" broke the shield guard");}
   else{ShieldOpen++;Event(ShadeEvent.Struck,at,by);HurtPlayer(c,d.Damage*4.5f*OpenPart(Post.difficulty),d.Hit,at,"blade "+d.Kind+" past a shield (swinging)");}
   return result;
  }
  // Someone who keeps a shield in front of them is a turtle even while they swing over it.
  float shieldTime;
  void WatchShield(float dt){shieldTime=target!=null&&target.ShieldUpToward(Chest)?Mathf.Min(4f,shieldTime+dt):Mathf.Max(0,shieldTime-dt*2f);}
  bool Turtling(float now){return target.ShieldUpToward(Chest)&&(now-target.LastSwingAt>1.2f||shieldTime>2.5f);}
  // Ground pound (0.4.18): only against someone who fights behind a shield. He jumps where he stands (the Leap move,
  // so no client needs an update) and drives the blade into the floor; the shockwave goes under any shield.
  // The jump takes about a second: step back out of the ring before he lands.
  internal const float PoundRadius=3f,PoundDamage=11f;
  internal static float PoundHurt(float distance){return distance>PoundRadius?0f:PoundDamage*(1f-.4f*distance/PoundRadius);}
  internal static float PoundRest(int difficulty){return Mathf.Lerp(11f,6f,(Mathf.Clamp(difficulty,1,5)-1)/4f);}
  bool pounding;float lastShieldBlock=-99,nextPound;
  bool PoundDue(float now,float d){return now>=nextPound&&d<2.6f&&target!=null&&target.HasShield&&(shieldTime>.8f||now-lastShieldBlock<4f);}
  bool Pound(float now,float d,Vector3 to){
   nextPound=now+1.5f;
   var land=position+to*Mathf.Clamp(d-1.2f,0f,1.2f);float y;
   if(!ShadeTerrain.Ground(land,1.6f,3.2f,out y)||Mathf.Abs(y-position.y)>1f)return false;land.y=y;
   Act(now,MoveKind.Leap,Mathf.Min(1.05f,Speed));pounding=true;
   MoveTo(now,land,.40f/actionSpeed,.62f/actionSpeed,MotionEase.Leap,1.3f);
   nextPound=now+PoundRest(Post.difficulty);comboLeft=0;
   Core.Log("SHADE_POUND post="+Post.id+" at="+target.Id+" dist="+d.ToString("0.0",Inv));
   return true;
  }
  void PoundLands(){
   var at=position;Event(ShadeEvent.Slam,at,0);
   foreach(var s in server.Seen){
    if(!s.Alive||!server.IsModded(s.Player)||!CanDuel(s.Player))continue;
    float hurt=PoundHurt(ShadeMath.FlatDistance(s.Feet,at));if(hurt<=0||Mathf.Abs(s.Feet.y-at.y)>1.2f)continue;
    HurtPlayer(s.C,hurt,HitKind.Blunt,s.Feet+Vector3.up*.3f,"ground pound");
   }
  }
  void ResetShields(){shieldGuards.Clear();shieldTime=0;lastShieldBlock=-99;nextPound=0;ShieldHeld=ShieldOpen=ShieldBroken=0;}
 }
}

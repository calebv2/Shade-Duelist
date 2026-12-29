using System.Collections.Generic;
using UnityEngine;

namespace ShadeDuelistMod {
 // How a Shade fights. He keeps his measure with short gliding steps,
 // circles (mirroring his challenger's side steps), reads incoming swings
 // after a human-like reaction time and parries, dodges or takes them on the
 // shield, punishes whiffs and blocked blows, strings attacks into combos,
 // feints, breaks turtles with his shield, goes around or under a raised
 // shield, shoves off a flailing challenger, and closes distance with
 // lunges, shield rushes, leaps and shadow dashes.
 internal sealed partial class ShadeUnit {
  float recoverUntil;
  float nextCloser,nextCallOut,nextAttackAt,nextStep,punishAt=-1,threatAt=-1,nextLeap,nextDash,nextWhirl,nextBash,nextLunge,nextRush,nextFlank,lateralFlipAt,feintAt,kiteSince=-1,lastSwingSeen=-99,thinkDt;
  readonly List<KeyValuePair<MoveKind,float>> weights=new List<KeyValuePair<MoveKind,float>>();
  readonly Queue<float> swings=new Queue<float>();
  int comboLeft,lateral=1,blockedTimes;bool parrySucceeded,tauntPending,wasReeling,mirrorNext;sbyte variant;
  MoveKind feintTo,queued,last1,last2;uint feintSeq;

  static readonly Dictionary<MoveKind,MoveKind[]> Follows=new Dictionary<MoveKind,MoveKind[]>{
   {MoveKind.Cleave,new[]{MoveKind.Rising,MoveKind.Sweep,MoveKind.Thrust,MoveKind.Reap}},
   {MoveKind.Rising,new[]{MoveKind.Crown,MoveKind.Cleave,MoveKind.Backhand}},
   {MoveKind.Sweep,new[]{MoveKind.Backhand,MoveKind.Thrust,MoveKind.Cleave,MoveKind.Reap}},
   {MoveKind.Backhand,new[]{MoveKind.Sweep,MoveKind.Thrust,MoveKind.Crown}},
   {MoveKind.Thrust,new[]{MoveKind.Sweep,MoveKind.Cleave,MoveKind.Reap}},
   {MoveKind.Crown,new[]{MoveKind.Thrust,MoveKind.Bash,MoveKind.Reap}},
   {MoveKind.Bash,new[]{MoveKind.Cleave,MoveKind.Crown,MoveKind.Thrust}},
   {MoveKind.Riposte,new[]{MoveKind.Sweep,MoveKind.Cleave,MoveKind.Reap}},
   {MoveKind.DashCut,new[]{MoveKind.Thrust}},
   {MoveKind.Reap,new[]{MoveKind.Rising,MoveKind.Sweep,MoveKind.Cleave,MoveKind.Thrust}},
   {MoveKind.Lunge,new[]{MoveKind.Backhand,MoveKind.Sweep}},
   {MoveKind.Rush,new[]{MoveKind.Cleave,MoveKind.Crown}},
  };

  Vector3 Chest {get{return position+Vector3.up*1.3f;}}
  static Vector3 RightOf(Vector3 forward){return new Vector3(forward.z,0,-forward.x);}

  // A challenger who keeps out of reach is run down faster and faster (up to three times his walking
  // pace after about nine seconds of it), so running away to heal does not work. It cools slowly once caught.
  float chase;
  // A blow is begun from a step further out than the blade reaches: he closes that step as he swings,
  // and keeps stepping after a challenger who moves while it winds up.
  const float StepIn=1.1f,StrikeAt=1.05f,StepReach=.8f;
  static bool Closer(MoveKind m){return m==MoveKind.Lunge||m==MoveKind.Rush||m==MoveKind.DashCut||m==MoveKind.Leap;}
  static float Reach(MoveDef md){return md.Attack&&md.Lunge>0&&!Closer(md.Kind)&&md.Kind!=MoveKind.Whirl&&md.Kind!=MoveKind.Bash?StepReach:0f;}
  float nextAim;
  void Advance(float now,float t){
   if(now<nextAim||t>=def.LiveFrom||target==null)return;nextAim=now+.08f;
   float left=(def.LungeTo-Mathf.Max(t,def.LungeFrom))/actionSpeed;if(left<.04f)return;
   var aim=target.Feet+target.Velocity*Mathf.Min(.2f,left)-position;aim.y=0;
   float step=Mathf.Clamp(aim.magnitude-StrikeAt,0f,def.Lunge+StepIn);if(step<.08f)return;
   Glide(now,aim,step,Mathf.Min(step/left,7.5f),MotionEase.Smooth,Mathf.Max(0,def.LungeFrom-t)/actionSpeed);
  }
  // A challenger who keeps slipping behind him gets a burst of energy that throws them back and hurts like a cut.
  readonly Queue<float> flanks=new Queue<float>();bool wasBehind;float behindSince,nextBurst;
  internal static bool BurstDue(int timesBehind,float heldBehind){return timesBehind>=2||heldBehind>.8f;}
  bool Flanked(float now,float d,Vector3 to){
   float off=Mathf.Abs(Mathf.DeltaAngle(yaw,ShadeMath.YawOf(to)));
   bool acting=Acting(now);
   // Only what the challenger did counts: not his own dash or side step carrying him past them.
   bool own=acting&&!(def.Attack&&Reach(def)>0);
   bool behind=d<3.4f&&off>105f;
   if(behind){if(!wasBehind){wasBehind=true;behindSince=own?now+99f:now;if(!own)flanks.Enqueue(now);}}
   else if(off<60f||d>=3.4f)wasBehind=false;
   while(flanks.Count>0&&now-flanks.Peek()>9f)flanks.Dequeue();
   if(!behind||own||now<nextBurst||!BurstDue(flanks.Count,now-behindSince))return false;
   Act(now,MoveKind.Burst,1f);
   flanks.Clear();wasBehind=false;nextBurst=now+7f;comboLeft=0;feintTo=queued=MoveKind.None;punishAt=threatAt=-1;
   nextAttackAt=now+def.Length+.1f;nextCloser=Mathf.Min(nextCloser,nextAttackAt);nextStep=nextAttackAt-.2f;
   Core.Log("SHADE_BURST post="+Post.id+" by="+target.Id);
   return true;
  }
  // A long weapon (a longsword or a spear) reaches further than an ordinary sword. At his usual measure he
  // stood inside its reach but outside his own, and got hit without answering. Against one he presses in
  // close, comes back in sooner after a gap closer, and answers a hit from out of his reach with one.
  internal const float OwnReach=1.35f;
  internal static float Outreach(float reach){return Mathf.Clamp(reach-OwnReach,0f,1.2f);}
  float Outreach(){return target!=null&&target.Armed?Outreach(target.Reach):0f;}
  internal static float MeasureAgainst(float measure,float outreach){return Mathf.Max(1.5f,measure-outreach*1.1f);}
  void StruckFromRange(float now,float d){
   if(mode!=ShadeMode.Duel||target==null||d<2.2f||queued!=MoveKind.None)return;
   // Close enough for a thrust with its step in; further out, a gap closer. Answered once his flinch is over.
   queued=d<2.6f?MoveKind.Thrust:now>=nextRush&&d>=2.8f&&d<5.2f?MoveKind.Rush:now>=nextLunge?MoveKind.Lunge:now>=nextDash?MoveKind.DashCut:MoveKind.Thrust;
   if(queued==MoveKind.None)return;
   punishAt=now+T.Reaction;nextCloser=Mathf.Min(nextCloser,now);
   Core.Log("SHADE_OUTREACHED post="+Post.id+" by="+target.Id+" dist="+d.ToString("0.0",Inv)+" reach="+target.Reach.ToString("0.0",Inv)+" answer="+queued);
  }
  internal static float ChaseBoost(float heat){return 1f+Mathf.Clamp((heat-1f)/4f,0f,2f);}
  float Approach {get{return T.Approach*ChaseBoost(chase);}}
  void Think(float now,float dt){
   thinkDt=dt;
   if(!KeepTarget(now))return;
   WatchShield(dt);
   var to=target.Feet-position;to.y=0;float d=to.magnitude;to=d>.01f?to/d:Quaternion.Euler(0,yaw,0)*Vector3.forward;
   chase=Mathf.Clamp(chase+(d>2.6f?dt:-dt*.5f),0f,9f);
   // A challenger who climbs out of reach is waited for underneath, and called back down.
   if(target.Feet.y-position.y>1.9f){Stalk(now,d,to);return;}

   // What the challenger has been doing lately: how often they swing, and whether they keep out of reach.
   if(target.LastSwingAt>lastSwingSeen+.25f){lastSwingSeen=target.LastSwingAt;swings.Enqueue(now);mirrorNext=Rand()<.55f;}
   while(swings.Count>0&&now-swings.Peek()>2.2f)swings.Dequeue();
   bool pressed=swings.Count>=4&&d<2.8f;
   if(d>2.9f){if(kiteSince<0)kiteSince=now;}else kiteSince=-1;

   // Swings coming at him (noticed now, answered after his reaction time).
   if(target.Incoming(Chest,2.7f)){if(threatAt<0)threatAt=now;}
   else if(now-target.LastSwingAt>.45f)threatAt=-1;

   // Coming out of a stagger or a broken guard he makes room instead of standing in reach.
   bool reeling=Acting(now)&&(action==MoveKind.Stagger||action==MoveKind.GuardBreak);
   if(wasReeling&&!reeling&&!Acting(now)){wasReeling=false;if(Recover(now,d,to))return;}
   wasReeling=reeling;
   if(!reeling&&Flanked(now,d,to))return;

   if(Acting(now)){
    float t=ActionTime(now);
    if(launchPending&&t>=def.LockAt){launchPending=false;Launch(now,d,to,t);}
    if(def.Attack&&!launchPending&&Reach(def)>0)Advance(now,t);
    if(def.Attack){
     // A feint belongs to the one blow it was planned for.
     if(feintTo!=MoveKind.None&&actionSeq!=feintSeq)feintTo=MoveKind.None;
     if(feintTo!=MoveKind.None&&t>=feintAt){var f=feintTo;feintTo=MoveKind.None;Act(now,f);AttackStarted(now);return;}
     if(comboLeft>0&&def.BranchAt>=0&&t>=def.BranchAt){
      var next=Follow(action,d);if(next!=MoveKind.None){comboLeft--;Act(now,next);AttackStarted(now);return;}
      comboLeft=0;
     }
    }
    if(action==MoveKind.Parry&&parrySucceeded&&t>=.22f){parrySucceeded=false;Act(now,MoveKind.Riposte);comboLeft=Rand()<.5f?1:0;AttackStarted(now);return;}
    return;
   }
   if(tauntPending){tauntPending=false;Act(now,MoveKind.Taunt,1f);nextAttackAt=now+2.5f;return;}

   if(IsArena&&now<recoverUntil){
    // A queued counter cannot cancel the recovery of the final move.
    punishAt=threatAt=-1;queued=MoveKind.None;return;
   }
   // Punish: after a whiff, a blocked blow, a dodge or a step around the shield.
   if(punishAt>0&&now>=punishAt){
    punishAt=-1;
    if(queued!=MoveKind.None){var q=queued;queued=MoveKind.None;if(Loose(q,d)&&StartAttack(now,q,d,to))return;}
    else if(d<2.7f){var m=d<1.5f&&now>=nextBash&&Rand()<.5f?MoveKind.Bash:MoveKind.Riposte;if(m==MoveKind.Bash)nextBash=now+4f;Act(now,m);comboLeft=Rand()<T.Counter?1:0;AttackStarted(now);return;}
   }
   if(target.Armed&&now-target.LastSwingAt>.35f&&now-target.LastSwingAt<.5f&&d<2.6f&&Rand()<T.Counter*dt*8f)punishAt=now+.05f;

   // Flailed at from close up: shove the challenger off with the shield, or spin clear.
   if(pressed&&d<2.1f&&Rand()<T.Counter*dt*5f&&Shove(now,d))return;

   // Defend. He reads the swing: back out of a flat cut, slip sideways past a chop or a thrust.
   if(threatAt>0&&now-threatAt>=T.Reaction){
    threatAt=-1;float r=Rand();
    var v=target.TipVelocity;float along=Mathf.Abs(Vector3.Dot(v,to)),vert=Mathf.Abs(v.y),flat=Mathf.Abs(Vector3.Dot(v,RightOf(to)));
    int slip=vert>flat*1.1f||along>flat*1.2f?1:flat>vert*1.2f?-1:0;
    float parry=T.Parry*(pressed?1.3f:1f);
    if(target.Armed&&r<parry){
     // Two parries in a row under a flurry is enough: the third answer is a shove, not another parry.
     if(pressed&&parryRun>=2&&d<2.3f&&Shove(now,d))return;
     parryRun++;Act(now,MoveKind.Parry);parrySucceeded=false;return;}
    if(r<parry+T.Dodge){Dodge(now,to,slip);return;}
    if(d<1.6f)Glide(now,-to,.35f,1.6f,MotionEase.Smooth);
    nextAttackAt=Mathf.Max(nextAttackAt,now+.25f);
   }

   // Attack.
   if(now>=nextAttackAt){var m=ChooseAttack(now,d,to);if(m!=MoveKind.None&&StartAttack(now,m,d,to))return;}

   // Footwork.
   if(now>=nextStep&&MotionDone(now))Footwork(now,d,to);
  }

  bool KeepTarget(float now){
   if(target!=null){var fresh=server.SeenOf(target.Id);if(fresh!=target)target=fresh;}
   // In the arena the contestant stays his opponent anywhere in the hall, at any height.
   bool ok=target!=null&&target.Alive&&(IsArena||ShadeMath.FlatDistance(target.Feet,Post.Position)<=Post.leash+Post.aggro*.5f&&
    ShadeMath.FlatDistance(target.Feet,position)<20f&&Mathf.Abs(target.Feet.y-position.y)<4f);
   if(ok){targetLostSince=-1;if(holdSince>=0)Resume();return true;}
   if(targetLostSince<0)targetLostSince=now;
   var next=FindChallenger(position,IsArena?40f:Mathf.Min(Post.aggro*1.3f,19f),false);
   if(next!=null){if(next!=target)Core.Log("SHADE_TARGET post="+Post.id+" now="+next.Id);target=next;targetLostSince=-1;if(holdSince>=0)Resume();return true;}
   if(Acting(now))return false;
   if(tauntPending){tauntPending=false;Act(now,MoveKind.Taunt,1f);return false;}
   if(now-targetLostSince>2.5f){
    // In the arena he never walks off and resets while the trial is open.
    if(HoldsRing)HoldRing(now);else GoHome(now,"no challenger ("+LostWhy()+")");
   }
   return false;
  }
  internal void OnKilled(PlayerController c){
   Core.Log("SHADE_VICTORY post="+Post.id);
   // A shockwave that kills keeps its own effect.
   if(!(ev==ShadeEvent.Slam&&Time.unscaledTime-evTime<.05f))Event(ShadeEvent.Kill,c.PlayerFeetPosition+Vector3.up*.8f,0);
   if(target!=null&&target.C==c){comboLeft=0;tauntPending=true;}
  }

  void ResetBrain(){ResetShields();chase=0;flanks.Clear();wasBehind=false;nextBurst=0;
   recoverUntil=0;punishAt=-1;threatAt=-1;comboLeft=0;blockedTimes=0;parrySucceeded=tauntPending=wasReeling=mirrorNext=false;
   feintTo=queued=last1=last2=MoveKind.None;swings.Clear();kiteSince=-1;holdSince=-1;steadyUntil=0;launchPending=false;parryRun=0;
  }

  void AttackStarted(float now){
   parryRun=0;
   if(IsArena&&def!=null){
    comboLeft=Mathf.Min(comboLeft,2);
    recoverUntil=now+def.Length/actionSpeed+.34f;
    if(action==MoveKind.Bash)nextBash=now+4f;
   }
   float gap=T.Gap*Mathf.Lerp(.6f,1.3f,Rand())*(Raging?.7f:1f);
   nextAttackAt=now+(def!=null?def.Length/actionSpeed:1f)+gap;
  }
  int parryRun;
  bool Shove(float now,float d){
   if(now>=nextBash&&InRange(MoveKind.Bash,d)){swings.Clear();parryRun=0;Act(now,MoveKind.Bash);nextBash=now+4f;comboLeft=Rand()<T.Counter?1:0;AttackStarted(now);return true;}
   if(now>=nextWhirl&&InRange(MoveKind.Whirl,d)){swings.Clear();parryRun=0;Act(now,MoveKind.Whirl);nextWhirl=now+7f;comboLeft=0;AttackStarted(now);return true;}
   return false;
  }
  MoveKind Follow(MoveKind from,float d){
   MoveKind[] list;if(!Follows.TryGetValue(from,out list))return MoveKind.None;
   // A combo against a shield held high goes low: it finishes with a Reap more often than not, and
   // mostly leaves out the chest-high cuts that would only find the shield.
   bool under=target!=null&&target.HasShield&&target.ShieldUpToward(Chest)&&target.ShieldCenter.y>target.Chest.y-.05f;
   if(under&&from!=MoveKind.Reap&&InRange(MoveKind.Reap,d)&&Rand()<.6f)
    foreach(var x in list)if(x==MoveKind.Reap)return x;
   int start=rng.Next(list.Length);
   for(int i=0;i<list.Length;i++){
    var m=list[(start+i)%list.Length];var md=ShadeMoves.Get(m);
    if(md==null||d<md.MinRange-.3f||d>md.MaxRange+.4f+Reach(md))continue;
    if(m==MoveKind.Bash&&now0<nextBash)continue;
    if(under&&(m==MoveKind.Sweep||m==MoveKind.Backhand||m==MoveKind.Cleave||m==MoveKind.Crown)&&Rand()<.7f)continue;
    return m;
   }
   return MoveKind.None;
  }
  float now0 {get{return Time.unscaledTime;}}

  MoveKind ChooseAttack(float now,float d,Vector3 to){
   var w=weights;w.Clear();
   if(d>=2.6f){
    // Out of sword reach: close with a lunge, a shield rush, a shadow dash or a leap.
    float k=d>=3.1f?1f:kiteSince>=0&&now-kiteSince>1.5f?1.2f:.5f;
    // One gap closer, then a breather: a challenger who keeps away still gets room to act.
    if(now>=nextCloser){
     if(now>=nextLunge)Add(w,MoveKind.Lunge,3*k,d);
     if(now>=nextRush)Add(w,MoveKind.Rush,2*k,d);
     if(now>=nextDash)Add(w,MoveKind.DashCut,2*k,d);
     if(now>=nextLeap)Add(w,MoveKind.Leap,1.5f*k,d);
    }
    if(d>=3.5f)return Pick(w);
   }
   bool turtle=Turtling(now);
   // Where the shield is held decides where he cuts: under a high shield, over a low one.
   bool high=target.HasShield&&target.ShieldCenter.y>target.Chest.y-.05f;
   bool weaponGuard=!target.HasShield&&target.Armed&&now-target.LastSwingAt>1.2f;
   // Mirror: answer about every other swing with the same kind of blow.
   if(Post.mirror&&mirrorNext&&now-target.LastSwingAt<.7f&&target.LastSwingVelocity.sqrMagnitude>4f){
    var v=target.LastSwingVelocity;float down=-v.y,flat=new Vector2(v.x,v.z).magnitude;
    var m=down>flat*1.1f?(Rand()<.5f?MoveKind.Crown:MoveKind.Cleave):v.y>flat*.9f?MoveKind.Rising:
     target.Tip.y<target.Feet.y+.95f?MoveKind.Reap:Vector3.Dot(v,RightOf(to))>0?MoveKind.Backhand:MoveKind.Sweep;
    if(InRange(m,d)){mirrorNext=false;return m;}
   }
   // Chest-high cuts only find a high shield, so against one he mostly goes low.
   bool under=turtle&&high;
   // A weapon that is only held up stops his light cuts but not his heavy ones, so he leans on those.
   Add(w,MoveKind.Cleave,under?1.5f:turtle?4:weaponGuard?2:3,d);Add(w,MoveKind.Rising,2,d);Add(w,MoveKind.Sweep,under?1.2f:weaponGuard?1.8f:2.5f,d);Add(w,MoveKind.Backhand,under?.8f:weaponGuard?1:1.5f,d);
   Add(w,MoveKind.Thrust,turtle?1.5f:2,d);
   Add(w,MoveKind.Reap,turtle?(high?7:1):2,d);
   Add(w,MoveKind.Crown,turtle?(high?1.5f:3.5f):weaponGuard?5:1.5f,d);
   if(now>=nextWhirl)Add(w,MoveKind.Whirl,turtle?1.5f:weaponGuard?2.5f:.7f,d);
   if(now>=nextBash)Add(w,MoveKind.Bash,turtle?4:.6f,d);
   // Someone behind a shield: the ground pound goes under it.
   if(PoundDue(now,d))w.Add(new KeyValuePair<MoveKind,float>(MoveKind.Leap,14));
   // Around the shield instead of into it.
   if(turtle&&now>=nextFlank&&d<3f)w.Add(new KeyValuePair<MoveKind,float>(MoveKind.Sidestep,5));
   if(blockedTimes>=1)Add(w,MoveKind.Crown,2,d);
   if(blockedTimes>=2){
    Add(w,MoveKind.Bash,now>=nextBash?2:0,d);Add(w,MoveKind.Thrust,1,d);if(now>=nextWhirl)Add(w,MoveKind.Whirl,1.5f,d);
    if(now>=nextFlank&&d<3f)w.Add(new KeyValuePair<MoveKind,float>(MoveKind.Sidestep,3));
   }
   return Pick(w);
  }
  // A weighted pick that avoids opening with the same blow twice running.
  MoveKind Pick(List<KeyValuePair<MoveKind,float>> w){
   float total=0;
   for(int i=0;i<w.Count;i++){
    var e=w[i];float k=e.Key==last1?.3f:e.Key==last2?.6f:1f;
    if(k!=1f)w[i]=e=new KeyValuePair<MoveKind,float>(e.Key,e.Value*k);
    total+=e.Value;
   }
   if(total<=0)return MoveKind.None;
   float r=Rand()*total;foreach(var e in w){r-=e.Value;if(r<=0)return e.Key;}
   return w[w.Count-1].Key;
  }
  static bool InRange(MoveKind m,float d){var md=ShadeMoves.Get(m);return md!=null&&d>=md.MinRange&&d<=md.MaxRange+Reach(md);}
  static bool Loose(MoveKind m,float d){var md=ShadeMoves.Get(m);return md!=null&&d>=md.MinRange-.3f&&d<=md.MaxRange+.4f+Reach(md);}
  static void Add(List<KeyValuePair<MoveKind,float>> w,MoveKind m,float weight,float d){if(weight>0&&InRange(m,d))w.Add(new KeyValuePair<MoveKind,float>(m,weight));}

  bool StartAttack(float now,MoveKind m,float d,Vector3 to){
   feintTo=MoveKind.None;
   if(m==MoveKind.Sidestep)return Flank(now,d,to);
   bool pound=m==MoveKind.Leap&&d<3f;
   if(pound){if(!Pound(now,d,to))return false;}
   else if(m==MoveKind.Leap){if(!Leap(now,d,to))return false;nextLeap=now+12f;comboLeft=0;}
   else if(m==MoveKind.DashCut){if(!Dash(now,d,to))return false;nextDash=now+8f;comboLeft=Rand()<.4f?1:0;}
   else if(m==MoveKind.Rush){if(!Rush(now,d,to)){nextRush=now+1.5f;return false;}nextRush=now+9f;comboLeft=Rand()<.35f?1:0;}
   else{
    Act(now,m);
    comboLeft=Rand()<.75f?rng.Next(0,T.Combo):0;
    // Feints: an overhead into a thrust, a chest-high cut into the legs, a chop into a backhand.
    if(Rand()<T.Feint){
     if(m==MoveKind.Crown){feintTo=MoveKind.Thrust;feintAt=.34f;}
     else if(m==MoveKind.Sweep){feintTo=MoveKind.Reap;feintAt=.30f;}
     else if(m==MoveKind.Cleave){feintTo=MoveKind.Backhand;feintAt=.30f;}
     feintSeq=actionSeq;
    }
    if(m==MoveKind.Whirl)nextWhirl=now+7f;if(m==MoveKind.Bash)nextBash=now+4f;if(m==MoveKind.Lunge)nextLunge=now+6f;
   }
   if(m==MoveKind.Bash||m==MoveKind.Crown||m==MoveKind.Thrust||m==MoveKind.Reap||m==MoveKind.Rush)blockedTimes=0;
   if(m==MoveKind.Lunge||m==MoveKind.Rush||m==MoveKind.DashCut||m==MoveKind.Leap&&!pound)nextCloser=now+def.Length/actionSpeed+Mathf.Lerp(2.5f,4.5f,Rand())*(1f-.5f*Outreach()/1.2f);
   last2=last1;last1=m;
   AttackStarted(now);
   return true;
  }
  bool Leap(float now,float d,Vector3 to){
   var land=target.Feet+target.Velocity*.45f-to*1.0f;
   var off=land-Post.Position;off.y=0;if(off.magnitude>Post.leash)return false;
   float y;if(!ShadeTerrain.Ground(land,2f,3.5f,out y)||Mathf.Abs(y-position.y)>2.5f)return false;land.y=y;
   if(!ShadeTerrain.Sight(position+Vector3.up*1.6f,land+Vector3.up*1.2f))return false;
   Act(now,MoveKind.Leap,Speed);
   MoveTo(now,land,.40f/actionSpeed,.62f/actionSpeed,MotionEase.Leap,1.6f);
   return true;
  }
  bool Dash(float now,float d,Vector3 to){
   var right=RightOf(to);int side=Rand()<.5f?1:-1;
   // Finish within the challenger's view in the enclosed ring.
   var dir=(to*(IsArena?d-1.08f:d+1.5f)+right*side*.55f);float len=dir.magnitude;
   var from=position;if(ShadeTerrain.Clear(from,from+dir,.3f,.95f)<len-.1f)return false;
   var end=from+dir;var off=end-Post.Position;off.y=0;if(off.magnitude>Post.leash+1f)return false;
   float y;if(!ShadeTerrain.Ground(end,1.6f,3.2f,out y)||Mathf.Abs(y-from.y)>1.5f)return false;end.y=y;
   Act(now,MoveKind.DashCut,Speed);variant=(sbyte)side;
   MoveTo(now,end,(IsArena?ShadeMoves.DashLaunch:.28f)/actionSpeed,.30f/actionSpeed,MotionEase.Dash);
   return true;
  }
  void Stalk(float now,float d,Vector3 to){
   threatAt=punishAt=-1;comboLeft=0;queued=feintTo=MoveKind.None;
   if(Acting(now))return;
   if(d>1.8f){
    if(now>=nextStep&&MotionDone(now)){float dist=Mathf.Min(d-1.4f,2.4f);if(Glide(now,to,dist,Approach,MotionEase.Smooth))nextStep=now+dist/Approach*.85f;else nextStep=now+.5f;}
    return;
   }
   if(now>=nextCallOut){nextCallOut=now+Mathf.Lerp(6f,9f,Rand());Act(now,MoveKind.Taunt,1f);}
  }
  // Shield-first charge in a straight line to where the challenger stood when it began; a side step avoids it.
  bool Rush(float now,float d,Vector3 to){
   float travel=d-.95f;if(travel<1.5f)return false;
   var from=position;var end=from+to*travel;
   var off=end-Post.Position;off.y=0;if(off.magnitude>Post.leash+.5f)return false;
   if(ShadeTerrain.Clear(from,end,.3f,.95f)<travel-.1f)return false;
   float y;if(!ShadeTerrain.Ground(end,1.6f,3.2f,out y)||Mathf.Abs(y-from.y)>1.5f)return false;
   Act(now,MoveKind.Rush,Speed);   // the charge itself starts in Launch
   return true;
  }
  // The moment his facing locks: where the challenger stands now decides the line and the length.
  bool launchPending;
  void Launch(float now,float d,Vector3 to,float t){
   if(action==MoveKind.Lunge){
    float lunge=Mathf.Clamp(Mathf.Min(def.Lunge,d-1.25f),0,def.Lunge);
    if(lunge>.05f)Glide(now,to,lunge,lunge/Mathf.Max(.05f,(def.LungeTo-def.LungeFrom)/actionSpeed),MotionEase.Smooth,Mathf.Max(0,def.LungeFrom-t)/actionSpeed);
   }else if(action==MoveKind.Rush){
    // About 9 m/s: the whole charge fits inside the move's live window.
    float travel=d-.95f;if(travel<.3f)return;
    float time=Mathf.Clamp(travel/9f,.30f,.46f)/actionSpeed;
    Glide(now,to,travel,travel/time,MotionEase.Smooth,Mathf.Max(0,ShadeMoves.RushLaunch-t)/actionSpeed);
   }
  }
  // Around the shield: a shadow step to the challenger's open side, then a cut from there.
  bool Flank(float now,float d,Vector3 to){
   nextFlank=now+6f;
   var right=RightOf(to);
   int s=Vector3.Dot(target.ShieldCenter-target.Chest,right)>0?-1:1;
   for(int attempt=0;attempt<2;attempt++,s=-s){
    float r=Mathf.Clamp(d,1.5f,2.0f);
    var dest=target.Feet-to*(r*.57f)+right*(s*r*.82f);   // about 55 degrees around the challenger
    var step=dest-position;step.y=0;float len=step.magnitude;if(len<.5f)continue;
    if(!Glide(now,step,len,len/.30f,MotionEase.Dash))continue;
    Act(now,MoveKind.Sidestep);variant=(sbyte)s;
    queued=Rand()<.4f?MoveKind.Riposte:s>0?MoveKind.Sweep:MoveKind.Backhand;punishAt=now+.36f;
    nextAttackAt=Mathf.Max(nextAttackAt,now+.5f);nextStep=now+.4f;
    return true;
   }
   return false;
  }
  // After a stagger or a broken guard: back out of reach (then lunge back in), or spin clear.
  bool Recover(float now,float d,Vector3 to){
   if(d>2.4f)return false;float r=Rand();
   if(r<.5f){
    if(!Glide(now,-to,1.6f,1.6f/.3f,MotionEase.Dash))return false;
    Act(now,MoveKind.Backstep);
    if(now>=nextLunge&&Rand()<.6f){queued=MoveKind.Lunge;punishAt=now+.5f;}
    nextAttackAt=Mathf.Max(nextAttackAt,now+.6f);return true;
   }
   if(r<.75f&&now>=nextWhirl&&InRange(MoveKind.Whirl,d)){Act(now,MoveKind.Whirl);nextWhirl=now+7f;comboLeft=0;last2=last1;last1=MoveKind.Whirl;AttackStarted(now);return true;}
   return false;
  }
  // slip: +1 prefers a side step, -1 a back step, 0 either.
  void Dodge(float now,Vector3 to,int slip=0){
   var right=RightOf(to);
   if(Rand()<(slip>0?.85f:slip<0?.25f:.55f)){
    int s=Rand()<.5f?1:-1;Act(now,MoveKind.Sidestep);variant=(sbyte)s;
    if(!Glide(now,right*s,1.3f,1.3f/.28f,MotionEase.Dash)){variant=(sbyte)-s;if(!Glide(now,-right*s,1.3f,1.3f/.28f,MotionEase.Dash))Glide(now,-to,1.2f,1.2f/.3f,MotionEase.Dash);}
    punishAt=Rand()<T.Counter?now+.45f:-1;
   }else{
    Act(now,MoveKind.Backstep);Glide(now,-to,1.4f,1.4f/.3f,MotionEase.Dash);
    // Out of reach now: the answer is a lunge back in.
    if(now>=nextLunge&&Rand()<T.Counter){queued=MoveKind.Lunge;punishAt=now+.5f;}else punishAt=-1;
   }
   nextAttackAt=Mathf.Max(nextAttackAt,now+.4f);
  }

  void Footwork(float now,float d,Vector3 to){
   float outreach=Outreach();float measure=MeasureAgainst(T.Measure-(Raging?.2f:0f),outreach);var right=RightOf(to);
   if(d>measure+.7f){
    float dist=Mathf.Min(d-measure,2.4f);
    if(!Glide(now,to+right*lateral*.25f,dist,Approach,MotionEase.Smooth))Glide(now,to,dist,Approach,MotionEase.Smooth);
    nextStep=now+dist/Approach*.85f;return;
   }
   if(d<(outreach>.1f?1f:1.25f)){
    if(Rand()<.3f){Act(now,MoveKind.Backstep);Glide(now,-to,1.1f,1.1f/.3f,MotionEase.Dash);}
    else Glide(now,-to+right*lateral*.3f,.6f,1.8f,MotionEase.Smooth);
    nextStep=now+.35f;return;
   }
   if(now>=lateralFlipAt){lateral=Rand()<.5f?-1:1;lateralFlipAt=now+Mathf.Lerp(1.2f,3.2f,Rand());}
   if(Post.mirror){float lv=Vector3.Dot(target.Velocity,right);if(Mathf.Abs(lv)>.35f)lateral=lv>0?1:-1;}
   float inOut=Mathf.Clamp((d-measure)*.8f+(Rand()-.5f)*.5f,-.8f,.8f);
   float len=Mathf.Lerp(.45f,.85f,Rand());
   if(!Glide(now,right*lateral+to*inOut,len,T.Circle,MotionEase.Smooth)){lateral=-lateral;Glide(now,right*lateral+to*inOut,len,T.Circle,MotionEase.Smooth);}
   nextStep=now+len/T.Circle*.9f+Rand()*.15f;
  }
 }
}

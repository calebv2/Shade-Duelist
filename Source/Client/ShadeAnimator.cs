using System;
using System.Collections.Generic;
using Alta.Character;
using Alta.Customization;
using Alta.Intelligence;
using HarmonyLib;
using UnityEngine;

namespace ShadeDuelistMod {
 // Drives one Shade's body on this client from the server state: root on the
 // server's motion, his own facing, the procedural pose (ShadePoser), the
 // sword and shield he holds, blade trail, cues and hit effects, and judges
 // his blade against the local player (hit, blocked by your shield, parried
 // by your weapon). Reports go to the server, which owns every outcome.
 [DefaultExecutionOrder(10000)]
 internal sealed class ShadeAnimator : MonoBehaviour {
  PlayerLikeSpectralGhost ghost;ShadePin pin;CharacterDummy dummy;Transform bodyRoot;
  readonly ShadePoser poser=new ShadePoser();
  Animator ownedAnimator;bool animatorWasEnabled,warned;int bodyPoseIndex=int.MinValue;
  float nextBindAt,nextLookAt,seed;int lastPoseFrame=-1;Matrix4x4 lastPoseRoot;
  static readonly System.Reflection.FieldInfo Handler=AccessTools.Field(typeof(PlayerLikeSpectralGhost),"handler");

  ShadeState state;uint actionSeq,eventSeq;bool actionKnown,eventKnown,moveStarted,modeKnown;ShadeMode lastMode;
  int nextCue;float adoptOffset;
  bool predicted;float predictedAt;MoveKind predictedMove;
  Vector3 impulse;float yaw;bool yawKnown;float mirrorBlend;
  float lastLocalFx=-9,lastTouchFx=-9;bool vanished,deathSound;
  // gear
  ShadeGearModel sword,shield;uint gearBuilt;float nextGearAsk;Vector3 lastSwordAt,lastShieldAt;bool swordDropped;Vector3 dropVelocity;float dropGround;bool dropLanded;
  readonly ShadeTrail trail=new ShadeTrail();GameObject[] eyes;
  // armor (Player Armor 0.11.9+ draws it on his rig)
  object armor;PlayerCustomizationHandler armorHandler,boundHandler;string armorLook="";bool armorShown,armorWarned;float nextArmorCheck;
  readonly HashSet<Material> looked=new HashSet<Material>();float lastRage;
  // judging
  uint judgedSeq;bool judged,beaten;Vector3 prevBase,prevTip;bool prevKnown;int prevFrame=-1;float lastGearReportAt=-9;
  // Where each held item and hand was on the last judged frame: fast swings are swept, not sampled.
  Pickup prevLeft,prevRight;Vector3 prevLeftPos,prevRightPos,prevLeftHand,prevRightHand;Quaternion prevLeftRot,prevRightRot;
  readonly Dictionary<Pickup,Bounds> itemBounds=new Dictionary<Pickup,Bounds>();

  internal uint Id {get{return ghost!=null&&ghost.Entity!=null?ghost.Entity.Identifier:0;}}

  internal void Initialize(PlayerLikeSpectralGhost source,ShadePin shadePin){
   pin=shadePin;if(ghost==source)return;RestorePose();ghost=source;
   bodyRoot=source!=null&&source.Entity!=null&&source.Entity.PrefabRoot!=null?source.Entity.PrefabRoot.transform:transform;nextBindAt=0;
   seed=(source!=null&&source.Entity!=null?source.Entity.Identifier%997u:0)*.37f;
  }
  internal void SetState(ShadeState next){
   if(next==null)return;var net=Core.Instance!=null?Core.Instance.Net:null;
   if(pin!=null)pin.SetState(next,net!=null?net.Lead:.06f);
   float now=Time.unscaledTime;
   if(!actionKnown){actionKnown=true;actionSeq=next.ActionSeq;moveStarted=true;nextCue=int.MaxValue;}
   else if(next.ActionSeq!=actionSeq){
    actionSeq=next.ActionSeq;
    if(predicted&&next.Action==predictedMove&&now-predictedAt<.7f){adoptOffset=(now-predictedAt)-(pin!=null?pin.ActionTime(now):0);}
    else{moveStarted=true;nextCue=0;adoptOffset=0;}
    predicted=false;judged=false;beaten=false;
   }
   if(!eventKnown){eventKnown=true;eventSeq=next.EventSeq;}
   else if(next.EventSeq!=eventSeq){eventSeq=next.EventSeq;OnEvent(next);}
   if(modeKnown&&next.Mode!=lastMode)OnMode(lastMode,next.Mode);
   lastMode=next.Mode;modeKnown=true;state=next;
  }
  internal void Release(bool vanish){
   if(vanish&&bodyRoot!=null&&state!=null&&state.Mode!=ShadeMode.Dead)ShadeFx.Vanish(bodyRoot.position);
   enabled=false;
  }
  // The ghost rebuilt its materials (outfit repacked): recolour now, not up to half a second later.
  internal void LookNow(){if(ghost!=null&&state!=null){looked.Clear();ShadeLook.ApplyBody(ghost,looked,lastRage);}}

  // ---------------------------------------------------------------- rig
  bool BindRig(){
   if(ghost==null)return false;
   var handler=Handler==null?null:Handler.GetValue(ghost) as PlayerCustomizationHandler;boundHandler=handler;
   if(handler==null||handler.CharacterDummy==null)return false;
   var current=handler.CharacterDummy;int requested=ShadeBodyPose.Requested(current);
   if(current==dummy&&poser.Bound&&poser.SkeletonRoot==current.Root&&bodyPoseIndex==requested)return true;
   RestorePose();dummy=current;
   if(!ShadeBodyPose.TryApply(current.Animator,requested))return false;
   var skeleton=current.Root;if(skeleton==null)return false;
   var bones=new Dictionary<string,Transform>(StringComparer.OrdinalIgnoreCase);
   if(current.RigMap!=null)foreach(var pair in current.RigMap.Bones)if(pair.Key!=null&&pair.Value!=null)bones[pair.Key.name]=pair.Value;
   foreach(var bone in skeleton.GetComponentsInChildren<Transform>(true)){var name=ShadeBones.Name(bone);if(!bones.ContainsKey(name))bones[name]=bone;}
   if(!poser.Bind(bodyRoot,skeleton,bones,current.transform)){if(!warned){warned=true;Core.Warn("SHADE_RIG_WAIT arm joints missing");}return false;}
   warned=false;
   ownedAnimator=current.Animator;if(ownedAnimator!=null){animatorWasEnabled=ownedAnimator.enabled;ownedAnimator.enabled=false;}
   bodyPoseIndex=requested;
   eyes=ShadeLook.MakeEyes(poser.EyeL,poser.EyeR);
   ApplyGearToPoser();
   looked.Clear();nextLookAt=0;
   Core.Log("SHADE_ANIMATION_BOUND id="+Id+" eyes="+(eyes!=null));
   return true;
  }
  void RestorePose(){
   poser.Restore();
   if(ownedAnimator!=null){ownedAnimator.enabled=animatorWasEnabled;ownedAnimator=null;}
   if(eyes!=null)foreach(var e in eyes)if(e!=null)Destroy(e);eyes=null;
   bodyPoseIndex=int.MinValue;lastPoseFrame=-1;
  }

  // ---------------------------------------------------------------- per frame
  void LateUpdate(){
   float now=Time.unscaledTime,dt=Mathf.Clamp(Time.deltaTime,0,.05f);
   if(bodyRoot==null||pin==null||state==null)return;
   if(!poser.Bound||now>=nextBindAt){nextBindAt=now+.5f;if(!BindRig())return;}
   if(now>=nextLookAt){nextLookAt=now+.5f;float rage=(state.Flags&ShadeFlags.Rage)!=0?1:0;if(rage!=lastRage){lastRage=rage;looked.Clear();}ShadeLook.ApplyBody(ghost,looked,rage);}
   EnsureGear(now);
   var target=ShadeSeenCache.Get(state.Target,now);
   MoveKind move;float mt;Current(now,out move,out mt);
   var def=ShadeMoves.Get(move,state.Post==0);
   UpdateYaw(now,dt,target,def,mt);
   pin.Yaw=yaw;pin.Pin();
   PlayCues(def,mt);
   poseDt=dt;ApplyPose(now,target,move,mt);
   PlaceGear(dt);
   Judge(now,def,mt);
   bool slashing=def!=null&&def.Attack&&mt>=def.LiveFrom-.08f&&mt<=def.LiveTo+.06f;
   if(!swordDropped&&sword!=null)trail.Update(slashing,poser.BladeStart,poser.BladeEnd,now);else trail.Clear();
   if(state.Mode==ShadeMode.Dead&&move==MoveKind.Death)Dying(mt);
   UpdateArmor(now);
  }
  // His armor follows his bones (Player Armor parents it to them); here we only say what and whether.
  void UpdateArmor(float now){
   if(armorLook.Length==0&&armor==null)return;
   var handler=boundHandler;
   if(armor!=null&&armorHandler!=handler){ShadeArmorLink.Dispose(armor);armor=null;}
   if(armor==null){
    if(armorLook.Length==0||handler==null)return;
    if(!ShadeArmorLink.CanDraw){if(!armorWarned){armorWarned=true;Core.Warn("SHADE_ARMOR_UNAVAILABLE "+ShadeArmorLink.Missing);}return;}
    armor=ShadeArmorLink.Create(handler);armorHandler=handler;if(armor==null)return;
   }
   // Hidden once he has vanished, and beyond the distance his body fades out.
   if(now>=nextArmorCheck){nextArmorCheck=now+.25f;armorShown=!vanished&&ShadeLook.InView(bodyRoot.position);}
   ShadeArmorLink.Update(armor,armorLook,armorShown);
  }
  float poseDt;ShadeSeen poseTarget;MoveKind poseMove;float poseTime;
  void ApplyPose(float now,ShadeSeen target,MoveKind move,float mt){
   if(!poser.Bound||dummy==null||dummy.Root!=poser.SkeletonRoot)return;
   poseTarget=target;poseMove=move;poseTime=mt;
   lastPoseFrame=Time.frameCount;lastPoseRoot=bodyRoot.localToWorldMatrix;
   if(ownedAnimator!=null)ownedAnimator.enabled=false;
   var i=new ShadePoser.Input{Dt=poseDt,Time=now,Mode=state.Mode,Velocity=pin.Velocity,Seed=seed,
    Arena=state.Post==0,Move=move,MoveTime=mt,MoveStarted=moveStarted,GuardSkill=state.Guard/100f,Rage=(state.Flags&ShadeFlags.Rage)!=0?1:0,
    GuardDown=(state.Flags&ShadeFlags.GuardDown)!=0||move==MoveKind.GuardBreak||move==MoveKind.Stagger,
    SwordDropped=swordDropped||sword==null&&gearBuilt!=0,Impulse=impulse};
   if(target!=null){
    var pos=pin.Position;float d=ShadeMath.FlatDistance(target.Feet,pos);
    i.HasTarget=true;i.TargetHead=target.Head;i.TargetDistance=d;
    if(target.Armed&&d<4.5f){i.HasThreat=true;i.Threat=target.Tip;i.ThreatVelocity=target.TipVelocity;}
    bool mirror=(state.Flags&ShadeFlags.Mirror)!=0&&target.Armed&&target.TipSpeed<2.2f&&d>1.2f&&d<4.5f&&state.Mode==ShadeMode.Duel;
    mirrorBlend=Mathf.MoveTowards(mirrorBlend,mirror?.7f:0,poseDt*1.5f);
    if(mirrorBlend>.001f){
     var toShade=ShadeMath.Flat(pos-target.Feet);var pr=Quaternion.LookRotation(ShadeMath.SafeNormal(toShade,Vector3.forward));
     var local=Quaternion.Inverse(pr)*(target.Hand-target.Feet);
     var sr=Quaternion.LookRotation(ShadeMath.SafeNormal(-toShade,Vector3.forward));
     i.HasMirror=true;i.MirrorHand=pos+sr*local;i.MirrorWeight=mirrorBlend;
    }
   }
   poser.Apply(i);
   moveStarted=false;impulse=Vector3.zero;poseDt=0;
  }
  // Stereo VR renders: re-solve once if the root moved after LateUpdate.
  void BeforeRender(){
   if(bodyRoot==null||state==null||!poser.Bound)return;
   if(lastPoseFrame==Time.frameCount&&lastPoseRoot.Equals(bodyRoot.localToWorldMatrix))return;
   ApplyPose(Time.unscaledTime,poseTarget,poseMove,poseTime);PlaceGear(0);
  }
  void BeforeCamera(Camera camera){BeforeRender();}
  void OnEnable(){Application.onBeforeRender+=BeforeRender;Camera.onPreCull+=BeforeCamera;nextBindAt=0;}
  void OnDisable(){Application.onBeforeRender-=BeforeRender;Camera.onPreCull-=BeforeCamera;Teardown();}
  void OnDestroy(){Application.onBeforeRender-=BeforeRender;Camera.onPreCull-=BeforeCamera;Teardown();}
  void Teardown(){RestorePose();DestroyGear();trail.Destroy();if(armor!=null){ShadeArmorLink.Dispose(armor);armor=null;armorHandler=null;}}

  // The move he is in and how far into it (server time, or our own prediction).
  void Current(float now,out MoveKind move,out float mt){
   if(predicted){move=predictedMove;mt=now-predictedAt;return;}
   move=state.Action;mt=pin.ActionTime(now);
   if(adoptOffset!=0){mt+=adoptOffset;adoptOffset*=Mathf.Exp(-Mathf.Clamp(Time.deltaTime,0,.1f)/.25f);if(Mathf.Abs(adoptOffset)<.002f)adoptOffset=0;}
   if(mt<0)mt=0;
  }
  void PlayCues(MoveDef def,float mt){
   if(def==null||def.Cues==null)return;
   if(nextCue==int.MaxValue){nextCue=0;while(nextCue<def.Cues.Length&&def.Cues[nextCue].T<=mt)nextCue++;return;}
   while(nextCue<def.Cues.Length&&def.Cues[nextCue].T<=mt){
    var c=def.Cues[nextCue++];if(mt-c.T>.3f)continue;
    if(c.Cue==Cue.DropSword)DropSword();
    ShadeFx.Cue(c.Cue,c.Cue==Cue.DropSword?poser.BladeEnd:bodyRoot.position,gameObject);
   }
  }

  void UpdateYaw(float now,float dt,ShadeSeen target,MoveDef def,float mt){
   if(!yawKnown){yawKnown=true;yaw=state.Yaw;}
   float want=state.Yaw;var pos=pin.Position;
   if(state.YawMode==YawMode.FaceTarget&&target!=null){var d=ShadeMath.Flat(target.Feet-pos);if(d.sqrMagnitude>.01f)want=ShadeMath.YawOf(d);}
   else if(state.YawMode==YawMode.FaceMotion){var m=ShadeMath.Flat(state.To-state.From);if(m.sqrMagnitude>.01f&&ShadeProtocol.MotionProgress(state.Ease,(pin.Elapsed(now)-state.MotionDelay)/Mathf.Max(.01f,state.MotionDuration))<1)want=ShadeMath.YawOf(m);}
   if(state.Mode==ShadeMode.Dead)return;
   // The same rule as ShadeUnit.UpdateYaw.
   float scale=ShadeMoves.TurnScale(def!=null&&mt<def.Length?def:null,mt,Mathf.DeltaAngle(yaw,want));if(scale<=0)return;
   float rate=Mathf.Lerp(200,420,(state.Difficulty-1)/4f)*scale;
   if(state.Mode!=ShadeMode.Duel)rate*=.6f;
   yaw=Mathf.MoveTowardsAngle(yaw,want,rate*dt);
  }

  // ---------------------------------------------------------------- events
  void OnEvent(ShadeState s){
   float now=Time.unscaledTime;var body=bodyRoot!=null?bodyRoot.position:s.From;var at=s.EventAt;
   var away=ShadeMath.SafeNormal(ShadeMath.Flat(body-at),bodyRoot!=null?-bodyRoot.forward:Vector3.back);
   int me=ShadeSeenCache.LocalId;bool mine=me!=0&&s.EventBy==me;
   bool predictedFx=mine&&now-lastLocalFx<.8f;
   switch(s.Event){
    case ShadeEvent.Hurt:impulse+=away*1.0f;break;
    case ShadeEvent.Blocked:case ShadeEvent.Parried:impulse+=away*.45f;if(predictedFx)return;break;
    case ShadeEvent.ShieldStruck:case ShadeEvent.Clash:impulse+=away*.3f;if(mine&&now-lastTouchFx<.8f)return;break;
    case ShadeEvent.Stagger:impulse+=away*.7f;break;
    case ShadeEvent.Burst:ShadePush.Burst(at,mine||s.Post!=0);break;
   }
   ShadeFx.Event(s.Event,at,body,gameObject);
  }
  void OnMode(ShadeMode from,ShadeMode to){
   var body=bodyRoot!=null?bodyRoot.position:Vector3.zero;
   if(to==ShadeMode.Dead){deathSound=false;vanished=false;}
   if(from==ShadeMode.Dead&&to!=ShadeMode.Dead){vanished=false;swordDropped=false;dropLanded=false;SetBodyVisible(true);nextArmorCheck=0;}
   if(to==ShadeMode.Return)ShadeFx.Cue(Cue.Grunt,body,gameObject);
  }
  void Dying(float mt){
   if(!deathSound&&mt>.05f){deathSound=true;ShadeFx.Sound("Phantom Death Sounds",bodyRoot.position+Vector3.up*1.4f);}
   if(!vanished&&mt>=2.6f){vanished=true;ShadeFx.Death(bodyRoot.position);SetBodyVisible(false);nextArmorCheck=0;}
  }
  void SetBodyVisible(bool on){
   if(dummy!=null&&dummy.MainRenderers!=null)foreach(var r in dummy.MainRenderers)if(r!=null)r.enabled=on;
   if(eyes!=null)foreach(var e in eyes)if(e!=null)e.SetActive(on);
   if(sword!=null&&sword.Anchor!=null)sword.Anchor.SetActive(on);if(shield!=null&&shield.Anchor!=null)shield.Anchor.SetActive(on);
  }

  // ---------------------------------------------------------------- gear
  void EnsureGear(float now){
   if(state.Gear==0||state.Gear==gearBuilt)return;
   ShadeView.Gear g;
   if(ShadeView.TryGear(state.Gear,out g)){
    var s=g.Sword;var h=g.Shield;
    DestroyGear();gearBuilt=state.Gear;armorLook=g.Armor??"";
    try{
     sword=ShadeGearBuilder.Build(s,false,"Shade sword (visual)");shield=ShadeGearBuilder.Build(h,true,"Shade shield (visual)");
     Hook(sword,false);Hook(shield,true);ApplyGearToPoser();
     Core.Log("SHADE_GEAR_BUILT id="+Id+" sword="+(sword!=null?sword.BladeFrom.ToString("0.00")+".."+sword.BladeTo.ToString("0.00"):"none")+" shield="+(shield!=null?"r="+shield.Radius.ToString("0.00"):"none"));
    }catch(Exception e){Core.Warn("SHADE_GEAR_FAILED "+e);}
    return;
   }
   if(now>=nextGearAsk&&Id!=0){nextGearAsk=now+3f;ClientCommandBridge.Send(ShadeProtocol.GearRequest(Id));}
  }
  void Hook(ShadeGearModel m,bool isShield){
   if(m==null)return;var c=m.Anchor.AddComponent<ShadeGearContact>();c.Shield=isShield;c.Touched=OnGearTouch;
  }
  void ApplyGearToPoser(){
   poser.BladeFrom=sword!=null?sword.BladeFrom:ShadePoser.BladeBase;poser.BladeTo=sword!=null?sword.BladeTo:ShadePoser.BladeTip;
   poser.ShieldFace=shield!=null?shield.Face:new Vector3(0,.014f,0);poser.ShieldSize=shield!=null?shield.Radius:ShadePoser.ShieldRadius;
  }
  void DestroyGear(){if(sword!=null)sword.Destroy();if(shield!=null)shield.Destroy();sword=shield=null;gearBuilt=0;swordDropped=false;}
  void PlaceGear(float dt){
   if(shield!=null&&shield.Anchor!=null){
    var p=poser.ShieldRootPosition;shield.Anchor.transform.SetPositionAndRotation(p,poser.ShieldRotation);
    if(dt>0){Colliders(shield,(p-lastShieldAt).magnitude/dt);lastShieldAt=p;}
   }
   if(sword!=null&&sword.Anchor!=null){
    if(swordDropped){if(dt>0)FallSword(dt);return;}
    var p=poser.SwordPosition;sword.Anchor.transform.SetPositionAndRotation(p,poser.SwordRotation);
    // The tip moves much faster than the grip: judge by the blade's middle.
    var mid=poser.BladeStart*.5f+poser.BladeEnd*.5f;if(dt>0){Colliders(sword,(mid-lastSwordAt).magnitude/dt);lastSwordAt=mid;}
   }
  }
  void Colliders(ShadeGearModel m,float speed){
   bool on=state!=null&&state.Mode!=ShadeMode.Dead&&speed<3f&&ShadeSeenCache.LocalNear(bodyRoot.position,6f);
   foreach(var c in m.Colliders)if(c!=null&&c.enabled!=on)c.enabled=on;
  }
  void DropSword(){
   if(sword==null||swordDropped)return;swordDropped=true;dropLanded=false;
   dropVelocity=pin.Velocity+bodyRoot.forward*.4f+Vector3.up*.6f;
   float y;dropGround=ShadeTerrain.Ground(poser.BladeEnd,1.5f,3f,out y)?y:bodyRoot.position.y;
   foreach(var c in sword.Colliders)if(c!=null)c.enabled=false;
  }
  void FallSword(float dt){
   if(dropLanded)return;var t=sword.Anchor.transform;
   dropVelocity+=Physics.gravity*dt;t.position+=dropVelocity*dt;
   var flat=Quaternion.LookRotation(Vector3.up,ShadeMath.SafeNormal(ShadeMath.Flat(t.up),bodyRoot.forward));
   t.rotation=Quaternion.RotateTowards(t.rotation,flat,dt*260f);
   if(t.position.y<=dropGround+.03f){var p=t.position;p.y=dropGround+.03f;t.position=p;t.rotation=flat;dropLanded=true;ShadeFx.Sound(SoundEffect.ObjectCollision,p,gameObject);}
  }

  // ---------------------------------------------------------------- the local player against his blade
  void Judge(float now,MoveDef def,float mt){
   var b0=poser.BladeStart;var b1=poser.BladeEnd;
   var me=ShadeSeenCache.Local(now);
   Controller rc=me!=null?me.C.RightController:null,lc=me!=null?me.C.LeftController:null;
   Pickup right=Guarding(Held(rc)),left=Guarding(Held(lc));
   Vector3 rh=rc!=null?rc.transform.position:Vector3.zero,lh=lc!=null?lc.transform.position:Vector3.zero;
   // A gap (rig rebinding, a hitch, re-enable) must not sweep through everything in between.
   bool continuous=prevKnown&&prevFrame==Time.frameCount-1&&(b1-prevTip).sqrMagnitude<1.2f*1.2f;
   bool live=!judged&&!swordDropped&&sword!=null&&def!=null&&def.Attack&&state.Mode==ShadeMode.Duel&&mt>=def.LiveFrom&&mt<=def.LiveTo&&!predicted;
   if(live&&continuous&&me!=null&&me.Alive&&ShadeSeenCache.Available&&(me.Feet-bodyRoot.position).sqrMagnitude<7f*7f){
    float travel=Mathf.Max((b1-prevTip).magnitude,(b0-prevBase).magnitude);int steps=Mathf.Clamp(Mathf.CeilToInt(travel/.04f),1,24);
    var head=me.Head;var chestTop=head-Vector3.up*.28f;var hips=me.Feet+Vector3.up*.80f;
    bool leftPrev=left!=null&&left==prevLeft,rightPrev=right!=null&&right==prevRight;
    for(int s=1;s<=steps&&!judged;s++){
     float u=s/(float)steps;var a=Vector3.Lerp(prevBase,b0,u);var b=Vector3.Lerp(prevTip,b1,u);Vector3 pl,pr=a;
     bool hl=TouchItem(left,leftPrev,prevLeftPos,prevLeftRot,u,a,b,out pl);
     bool hr=!hl&&TouchItem(right,rightPrev,prevRightPos,prevRightRot,u,a,b,out pr);
     if(hl||hr){
      var held=hl?left:right;var point=hl?pl:pr;bool isShield=ShadeSeen.IsShield(held);
      // A shield stops anything. A weapon stops a light blow only when it is swung into his blade.
      if(isShield||(!ShadeMoves.Heavy(def)&&me.TipSpeed>=ShadeMoves.ParrySpeed)){
       Report(isShield?ShadeProtocol.ReportKind.ShieldBlocked:ShadeProtocol.ReportKind.WeaponParried,point,isShield?0:me.TipSpeed);
       Predict(isShield,point,state.Post==0&&def.Armored(mt));break;
      }
      if(!beaten){beaten=true;lastLocalFx=Time.unscaledTime;ShadeFx.Event(ShadeEvent.Clash,point,bodyRoot.position,gameObject);}
     }
     float t;
     if(ShadeMath.PointSegment(head,a,b,out t)<=.16f*.16f){Report(ShadeProtocol.ReportKind.HitMe,Vector3.Lerp(a,b,t),beaten?3:1);break;}
     float sa,sb;
     if(ShadeMath.SegmentSegment(a,b,hips,chestTop,out sa,out sb)<=.24f*.24f){Report(ShadeProtocol.ReportKind.HitMe,Vector3.Lerp(a,b,sa),beaten?3:0);break;}
     if(rc!=null&&ShadeMath.PointSegment(Vector3.Lerp(prevRightHand,rh,u),a,b,out t)<=.07f*.07f||
        lc!=null&&ShadeMath.PointSegment(Vector3.Lerp(prevLeftHand,lh,u),a,b,out t)<=.07f*.07f){Report(ShadeProtocol.ReportKind.HitMe,Vector3.Lerp(a,b,t),2);break;}
    }
    // A shield bash lands with the shield's face.
    if(!judged&&def.ShieldLive&&shield!=null){
     var sc=poser.ShieldCenter;float sa2,sb2;
     if(ShadeMath.SegmentSegment(sc,sc,hips,chestTop,out sa2,out sb2)<=Mathf.Pow(shield.Radius*.6f+.22f,2)){
      var s0=sc-poser.ShieldNormal*.1f;var s1=sc+poser.ShieldNormal*.15f;Vector3 p;
      if(TouchItem(left,false,Vector3.zero,Quaternion.identity,1,s0,s1,out p)||TouchItem(right,false,Vector3.zero,Quaternion.identity,1,s0,s1,out p))Report(ShadeProtocol.ReportKind.ShieldBlocked,p,0);
      else Report(ShadeProtocol.ReportKind.HitMe,sc,0);
     }
    }
   }
   prevBase=b0;prevTip=b1;prevKnown=true;prevFrame=Time.frameCount;
   prevLeft=left;prevRight=right;prevLeftHand=lh;prevRightHand=rh;
   if(left!=null){prevLeftPos=left.transform.position;prevLeftRot=left.transform.rotation;}
   if(right!=null){prevRightPos=right.transform.position;prevRightRot=right.transform.rotation;}
  }
  static Pickup Held(Controller c){return c!=null&&c.Interactor!=null?c.Interactor.InteractingWith as Pickup:null;}
  // Only a shield or a weapon stops his blade (not a torch, food or a log).
  static Pickup Guarding(Pickup p){return ShadeSeen.IsShield(p)||ShadeSeen.IsWeapon(p)?p:null;}
  bool TouchItem(Pickup p,bool hasPrev,Vector3 prevPos,Quaternion prevRot,float u,Vector3 a,Vector3 b,out Vector3 point){
   point=a;if(p==null)return false;
   Bounds local;
   if(!itemBounds.TryGetValue(p,out local)){if(itemBounds.Count>16)itemBounds.Clear();if(!ShadeShapes.ItemBounds(p.transform,p.Colliders,out local))local=new Bounds(Vector3.zero,Vector3.zero);itemBounds[p]=local;}
   if(local.size.sqrMagnitude<1e-6f)return false;
   var t=p.transform;var scale=t.lossyScale;var pos=t.position;var rot=t.rotation;
   if(hasPrev){pos=Vector3.Lerp(prevPos,pos,u);rot=Quaternion.Slerp(prevRot,rot,u);}
   var half=Vector3.Scale(local.extents,scale);var center=pos+rot*Vector3.Scale(local.center,scale);
   float k=ShadeMath.SegmentBox(a,b,center,rot,half,.02f);
   if(k<0)return false;point=Vector3.Lerp(a,b,k);return true;
  }
  void Report(ShadeProtocol.ReportKind kind,Vector3 at,float value){
   judged=true;judgedSeq=actionSeq;
   var net=Core.Instance!=null?Core.Instance.Net:null;if(net==null)return;
   net.Report(new ShadeProtocol.Report{Id=Id,ActionSeq=actionSeq,Kind=kind,At=at,Value=value},true);
  }
  // Your shield or weapon stopped his blade: show it now, before the server's answer arrives.
  void Predict(bool isShield,Vector3 at,bool armored){
   lastLocalFx=Time.unscaledTime;
   ShadeFx.Event(isShield?ShadeEvent.Blocked:ShadeEvent.Parried,at,bodyRoot.position,gameObject);
   if(armored)return; // Block effects still play when the server keeps the attack going.
   predicted=true;predictedAt=Time.unscaledTime;predictedMove=MoveKind.Recoil;moveStarted=true;nextCue=0;
   impulse+=ShadeMath.SafeNormal(ShadeMath.Flat(bodyRoot.position-at),-bodyRoot.forward)*.45f;
  }
  // Your held item hit his sword or shield.
  void OnGearTouch(ShadeGearContact contact,Collision c){
   if(c==null||c.rigidbody==null)return;var me=ShadeSeenCache.Local(Time.unscaledTime);if(me==null)return;
   var p=c.rigidbody.GetComponentInParent<Pickup>();if(p==null)return;
   var mc=me.C;if(p!=Held(mc.RightController)&&p!=Held(mc.LeftController))return;
   float speed=c.relativeVelocity.magnitude;if(speed<.6f)return;
   float now=Time.unscaledTime;if(now-lastGearReportAt<.3f)return;lastGearReportAt=now;
   var at=c.contactCount>0?c.GetContact(0).point:contact.transform.position;
   Report2(contact.Shield?ShadeProtocol.ReportKind.StruckShield:ShadeProtocol.ReportKind.StruckSword,at,speed);
   if(now-lastTouchFx>.15f){lastTouchFx=now;ShadeFx.Event(contact.Shield?ShadeEvent.ShieldStruck:ShadeEvent.Clash,at,bodyRoot.position,gameObject);impulse+=ShadeMath.SafeNormal(ShadeMath.Flat(bodyRoot.position-at),-bodyRoot.forward)*Mathf.Clamp(speed*.05f,.05f,.3f);}
  }
  void Report2(ShadeProtocol.ReportKind kind,Vector3 at,float value){
   var net=Core.Instance!=null?Core.Instance.Net:null;if(net==null)return;
   net.Report(new ShadeProtocol.Report{Id=Id,ActionSeq=actionSeq,Kind=kind,At=at,Value=value},false);
  }
 }

 // What this client sees of each player near a Shade (shared by all Shades, updated once a frame).
 internal static class ShadeSeenCache {
  static readonly Dictionary<int,ShadeSeen> seen=new Dictionary<int,ShadeSeen>();
  static readonly Dictionary<int,int> frame=new Dictionary<int,int>();
  internal static int LocalId {get{var c=PlayerController.Current;return c!=null&&c.NetworkPlayer!=null&&c.NetworkPlayer.UserInfo!=null?c.NetworkPlayer.UserInfo.Identifier:0;}}
  internal static bool Available {get{var n=Core.Instance!=null?Core.Instance.Net:null;return n!=null&&n.Available;}}
  internal static ShadeSeen Local(float now){int id=LocalId;return id==0?null:Get(id,now);}
  internal static bool LocalNear(Vector3 at,float radius){var c=PlayerController.Current;return c!=null&&(c.PlayerFeetPosition-at).sqrMagnitude<radius*radius;}
  internal static ShadeSeen Get(int id,float now){
   if(id==0)return null;
   ShadeSeen s;int f;
   if(seen.TryGetValue(id,out s)&&frame.TryGetValue(id,out f)&&f==Time.frameCount)return s.C!=null?s:null;
   PlayerController c=null;
   if(id==LocalId)c=PlayerController.Current;
   else foreach(var ip in Player.AllPlayers){var p=ip as Player;if(p!=null&&p.UserInfo!=null&&p.UserInfo.Identifier==id){c=p.PlayerController;break;}}
   if(c==null){seen.Remove(id);return null;}
   if(s==null||s.C!=c){s=new ShadeSeen{C=c,Player=c.NetworkPlayer,Id=id};seen[id]=s;if(seen.Count>32){seen.Clear();frame.Clear();seen[id]=s;}}
   try{s.Update(now);}catch{}
   frame[id]=Time.frameCount;
   return s;
  }
 }
}
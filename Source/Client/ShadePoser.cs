using System.Collections.Generic;
using UnityEngine;

namespace ShadeDuelistMod {
 // The Shade's whole pose, free of game types so the same code drives the
 // mod and the offline preview render. Weapon first: every frame the sword
 // and shield get a pose (guard tracking the player, or the current move),
 // then the arms reach for them with IK, the body twists, leans and floats
 // around that, and springs add weight, overshoot and hit reactions.
 // Every Apply starts from the rest pose, so nothing drifts between frames or eyes.
 internal sealed class ShadePoser {
  internal struct Input {
   internal bool Arena;
   internal float Dt,Time;internal ShadeMode Mode;internal Vector3 Velocity;
   internal bool HasTarget;internal Vector3 TargetHead;internal float TargetDistance;
   internal bool HasThreat;internal Vector3 Threat,ThreatVelocity;   // the player's weapon (world)
   internal bool HasMirror;internal Vector3 MirrorHand;internal float MirrorWeight;
   internal MoveKind Move;internal float MoveTime;internal bool MoveStarted;
   internal float GuardSkill,Rage;internal bool GuardDown,SwordDropped;
   internal Vector3 Impulse;internal float Seed;
  }

  // Sword: palm grips the handle at local (0,-0.2,0); blade is local +Y, true edge local +X.
  internal static Vector3 SwordGrip=new Vector3(0,-.20f,0);
  internal const float BladeBase=.02f,BladeTip=.81f;
  // The blade of what he actually holds, along the sword frame's +Y (set from the gear).
  internal float BladeFrom=BladeBase,BladeTo=BladeTip;
  // Shield: palm on the handle bar 6 cm behind the face; face normal local +Y, bar along local +Z.
  internal static Vector3 ShieldGrip=new Vector3(0,-.067f,0);
  internal const float ShieldRadius=.42f;
  // Face centre and radius of what he actually holds in the shield frame (set from the gear).
  internal Vector3 ShieldFace=new Vector3(0,.014f,0);internal float ShieldSize=ShieldRadius;
  // How the palm frame (forward = fingers, up = palm normal) sits in each item's frame.
  internal static Quaternion GripRight=Quaternion.LookRotation(Vector3.right,Vector3.forward);
  internal static Quaternion GripLeft=Quaternion.LookRotation(Vector3.up,Vector3.left);

  // ---------------------------------------------------------------- rig
  internal Transform BodyRoot,SkeletonRoot,Chest,Neck1,Neck2,Head;
  internal Transform ClavL,ClavR,ArmL,ArmR,ElbowL,ElbowR,ForeL,ForeR,HandL,HandR,Spine1,Spine2,Low1,Low2;
  readonly Dictionary<Transform,Quaternion> rest=new Dictionary<Transform,Quaternion>();
  Vector3 skeletonRest;bool bound;
  readonly ShadeHand fingersR=new ShadeHand(),fingersL=new ShadeHand();
  readonly ShadeEyePose eyes=new ShadeEyePose();
  internal Transform EyeL,EyeR;
  internal bool Bound {get{return bound;}}

  // ---------------------------------------------------------------- outputs (world)
  internal Vector3 SwordPosition,BladeStart,BladeEnd,ShieldCenter,ShieldNormal;internal Quaternion SwordRotation,ShieldRotation;
  internal Vector3 FrameOrigin;internal Quaternion FrameRotation;
  // Last pose in the body frame, used as the start of the next move.
  SwordPose lastSword;BodyPose lastBody;ShieldPose lastShield;bool hasLast;
  SwordPose startSword;BodyPose startBody;ShieldPose startShield;

  // ---------------------------------------------------------------- springs and memory
  Spring leanPitch,leanRoll,hitPitch,hitRoll,hitYaw,headYaw,headPitch,tailPitch,tailRoll,stepDip;
  Spring3 hitOffset,shieldCenter,shieldNormal,mirror;
  Vector3 lastVelocity,accel;float stepPhase;Vector3 edge=Vector3.up;bool edgeKnown;
  readonly Vector3[] threatPos=new Vector3[64];readonly float[] threatAt=new float[64];int threatCount,threatHead;
  float clock;

  internal bool Bind(Transform bodyRoot,Transform skeletonRoot,IDictionary<string,Transform> bones,Transform renderers){
   Restore();BodyRoot=bodyRoot;SkeletonRoot=skeletonRoot;
   Chest=F(bones,"chest_jnt");Neck1=F(bones,"neck_01_jnt");Neck2=F(bones,"neck_02_jnt");Head=F(bones,"head_jnt");
   ClavL=F(bones,"clavicle_L_jnt");ClavR=F(bones,"clavicle_R_jnt");ArmL=F(bones,"shoulder_L_jnt");ArmR=F(bones,"shoulder_R_jnt");
   ElbowL=F(bones,"elbow_L_jnt");ElbowR=F(bones,"elbow_R_jnt");ForeL=F(bones,"forearm_L_jnt");ForeR=F(bones,"forearm_R_jnt");
   HandL=F(bones,"wrist_L_jnt");HandR=F(bones,"wrist_R_jnt");
   Spine1=F(bones,"spine_01_jnt");Spine2=F(bones,"spine_02_jnt");Low1=F(bones,"lowerBody_01_jnt");Low2=F(bones,"lowerBody_02_jnt");
   EyeL=F(bones,"eye_L_jnt");EyeR=F(bones,"eye_R_jnt");
   if(bodyRoot==null||skeletonRoot==null||Chest==null||Head==null||ArmL==null||ArmR==null||ElbowL==null||ElbowR==null||HandL==null||HandR==null)return false;
   rest.Clear();
   foreach(var t in new[]{SkeletonRoot,Chest,Neck1,Neck2,Head,ClavL,ClavR,ArmL,ArmR,ElbowL,ElbowR,ForeL,ForeR,HandL,HandR,Spine1,Spine2,Low1,Low2})
    if(t!=null&&!rest.ContainsKey(t))rest[t]=t.localRotation;
   skeletonRest=skeletonRoot.localPosition;
   fingersR.Bind(HandR,bones,renderers,true);fingersL.Bind(HandL,bones,renderers,false);eyes.Bind(skeletonRoot);
   bound=true;hasLast=false;threatCount=0;edgeKnown=false;
   shieldCenter.Reset(GuardShieldCenter);shieldNormal.Reset(GuardShieldNormal);mirror.Reset(Vector3.zero);
   return true;
  }
  static Transform F(IDictionary<string,Transform> bones,string name){Transform t;return bones.TryGetValue(name,out t)?t:null;}

  internal void Restore(){
   fingersR.Restore();fingersL.Restore();eyes.Clear();
   foreach(var p in rest)if(p.Key!=null)p.Key.localRotation=p.Value;
   if(bound&&SkeletonRoot!=null)SkeletonRoot.localPosition=skeletonRest;
   bound=false;
  }
  void ResetBones(){foreach(var p in rest)if(p.Key!=null)p.Key.localRotation=p.Value;SkeletonRoot.localPosition=skeletonRest;}

  // ---------------------------------------------------------------- frame helpers
  Vector3 Up {get{return FrameRotation*Vector3.up;}}
  Vector3 Right {get{return FrameRotation*Vector3.right;}}
  Vector3 Fwd {get{return FrameRotation*Vector3.forward;}}
  Vector3 ToWorld(Vector3 local){return FrameOrigin+FrameRotation*local;}
  Vector3 ToLocal(Vector3 world){return Quaternion.Inverse(FrameRotation)*(world-FrameOrigin);}
  Vector3 DirToWorld(Vector3 local){return FrameRotation*local;}
  Vector3 DirToLocal(Vector3 world){return Quaternion.Inverse(FrameRotation)*world;}

  // ---------------------------------------------------------------- guards
  SwordPose GuardSword(Input i,Vector3 headLocal,out Vector3 guardEdge){
   float t=i.Time,seed=i.Seed;
   if(i.Mode==ShadeMode.Dormant||i.Mode==ShadeMode.Alert){
    guardEdge=Vector3.forward;
    return new SwordPose{Grip=new Vector3(.04f,1.03f+.004f*Mathf.Sin(t*1.3f),.40f),Dir=new Vector3(0,-1,.02f).normalized};
   }
   if(i.Mode==ShadeMode.Return||i.Mode==ShadeMode.Rising||i.Mode==ShadeMode.Dead){
    guardEdge=Vector3.forward;
    return new SwordPose{Grip=new Vector3(.25f,1.08f+.006f*Mathf.Sin(t*1.6f),.14f),Dir=new Vector3(.05f,-.50f,1f).normalized};
   }
   float high=1-ShadeMath.Remap(2.5f,3.6f,i.HasTarget?i.TargetDistance:9);
   var gripHigh=new Vector3(.22f,1.52f,.20f);var gripLow=new Vector3(.25f,1.10f,.16f);
   var grip=Vector3.Lerp(gripLow,gripHigh,high);
   grip.y+=.010f*Mathf.Sin(t*1.6f+seed)+.004f*ShadeNoise.Wave(t*.7f,seed);grip.z+=.006f*Mathf.Sin(t*.9f+1+seed);
   var baseDir=Vector3.Slerp(new Vector3(-.10f,.42f,1).normalized,new Vector3(-.12f,-.04f,1).normalized,high);
   var aim=i.HasTarget?headLocal-Vector3.up*Mathf.Lerp(.45f,.05f,high):grip+baseDir;
   var dir=ShadeMath.SafeNormal(aim-grip,baseDir);
   dir=Vector3.RotateTowards(baseDir,dir,35*Mathf.Deg2Rad,0);
   // The point idles in small circles like a fencer's.
   dir=Quaternion.Euler(3.5f*Mathf.Sin(t*.8f+seed),3.5f*Mathf.Cos(t*.8f+seed),0)*dir;
   // Mirror: hold the sword where the challenger's reflection would.
   if(i.HasMirror&&i.MirrorWeight>.001f){
    var m=mirror.X;
    var shoulder=new Vector3(.18f,1.44f,-.04f);var rel=m-shoulder;if(rel.magnitude>.55f)rel=rel.normalized*.55f;m=shoulder+rel;
    m.y=Mathf.Clamp(m.y,.95f,1.90f);m.z=Mathf.Max(m.z,.05f);
    grip=Vector3.Lerp(grip,m,i.MirrorWeight*.8f);
   }
   // Edge down, like a real katana guard: the blade's curve rises toward the tip.
   guardEdge=Vector3.down;
   return new SwordPose{Grip=grip,Dir=dir};
  }
  BodyPose GuardBody(Input i){
   float t=i.Time,seed=i.Seed;float breath=Mathf.Sin(t*1.7f+seed);
   switch(i.Mode){
    case ShadeMode.Dormant:return new BodyPose{Bend=10+1.2f*breath,Head=24,Lean=3,Dip=-.03f};
    case ShadeMode.Alert:return new BodyPose{Bend=6+1.2f*breath,Head=4,Lean=2,Dip=-.02f};
    case ShadeMode.Return:case ShadeMode.Rising:case ShadeMode.Dead:return new BodyPose{Twist=4,Bend=3+breath,Lean=1};
   }
   float high=1-ShadeMath.Remap(2.5f,3.6f,i.HasTarget?i.TargetDistance:9);
   return new BodyPose{Twist=Mathf.Lerp(12,18,high)+3*ShadeNoise.Wave(t*.35f,seed),Bend=4+3*high+1.3f*breath,Lean=2+2*high,Dip=-.03f*high,Tilt=1.5f*ShadeNoise.Wave(t*.27f,seed+3)};
  }
  ShieldPose GuardShieldFixed(Input i){
   switch(i.Mode){
    case ShadeMode.Dormant:case ShadeMode.Alert:return new ShieldPose{W=1,Center=new Vector3(-.36f,.98f,.02f),Normal=new Vector3(-.95f,0,.30f).normalized};
    case ShadeMode.Return:case ShadeMode.Rising:case ShadeMode.Dead:return new ShieldPose{W=1,Center=new Vector3(-.30f,1.08f,.20f),Normal=new Vector3(-.30f,0,1).normalized};
   }
   return new ShieldPose{W=0};
  }

  internal static Vector3 GuardShieldCenter=new Vector3(-.30f,1.20f,.30f);
  internal static Vector3 GuardShieldNormal=new Vector3(-.38f,0,.93f).normalized;
  // Reaction-delayed tracking of the player's weapon with the shield.
  void TrackShield(Input i,float dt){
   if(i.HasThreat){
    threatHead=(threatHead+1)%threatPos.Length;threatPos[threatHead]=i.Threat+i.ThreatVelocity*.12f;threatAt[threatHead]=clock;threatCount=Mathf.Min(threatCount+1,threatPos.Length);
   }
   float reaction=Mathf.Lerp(.30f,.11f,i.GuardSkill);
   Vector3 seen=Vector3.zero;bool have=false;
   for(int k=0;k<threatCount;k++){int idx=(threatHead-k+threatPos.Length)%threatPos.Length;if(clock-threatAt[idx]>=reaction){seen=threatPos[idx];have=true;break;}}
   if(have&&clock-threatAt[threatHead]>1f)have=false;
   var chest=new Vector3(0,1.32f,0);
   Vector3 center,normal;
   if(i.GuardDown||!have){center=i.GuardDown?new Vector3(-.36f,1.02f,.14f):GuardShieldCenter;normal=i.GuardDown?new Vector3(-.6f,0,.8f).normalized:GuardShieldNormal;}
   else{
    var local=ToLocal(seen);var to=local-chest;
    if(to.magnitude>2.7f){center=GuardShieldCenter;normal=GuardShieldNormal;}
    else{
     float yaw=Mathf.Clamp(Mathf.Atan2(to.x,to.z)*Mathf.Rad2Deg,-75,35);
     float pitch=Mathf.Clamp(Mathf.Atan2(to.y,new Vector2(to.x,to.z).magnitude)*Mathf.Rad2Deg,-35,55);
     var dir=Quaternion.Euler(-pitch,yaw,0)*Vector3.forward;
     // Close threats pull the shield across; far ones leave it at the side so the body stays readable.
     float urgency=1-ShadeMath.Remap(.9f,2.4f,to.magnitude);
     var block=chest+dir*.40f+new Vector3(-.12f,0,0);block.y=Mathf.Clamp(block.y,.95f,1.80f);
     center=Vector3.Lerp(GuardShieldCenter,block,.35f+.65f*urgency);
     normal=ShadeMoves.Slerp(GuardShieldNormal,dir,.4f+.6f*urgency);
    }
   }
   float freq=Mathf.Lerp(2.2f,6.5f,i.GuardSkill);
   shieldCenter.Step(center,freq,.9f,dt);shieldNormal.Step(normal,freq,.9f,dt);
  }

  // ---------------------------------------------------------------- apply
  internal void Apply(Input i){
   if(!bound)return;float dt=Mathf.Clamp(i.Dt,0,.05f);clock+=dt;
   ResetBones();

   // Locomotion lean and footwork from the root's motion.
   var vLocal=Quaternion.Inverse(BodyRoot.rotation)*i.Velocity;vLocal.y=0;
   if(dt>0){var a=(vLocal-lastVelocity)/dt;accel=Vector3.Lerp(accel,a,Mathf.Clamp01(dt*10));lastVelocity=vLocal;}
   leanPitch.Step(Mathf.Clamp(vLocal.z*3.2f+accel.z*.35f,-12,14),2.8f,.6f,dt);
   leanRoll.Step(Mathf.Clamp(-vLocal.x*3.2f-accel.x*.35f,-12,12),2.8f,.6f,dt);
   tailPitch.Step(Mathf.Clamp(vLocal.z*6+accel.z*.8f,-25,30),2.2f,.45f,dt);
   tailRoll.Step(Mathf.Clamp(-vLocal.x*6-accel.x*.8f,-25,25),2.2f,.45f,dt);
   float speed=vLocal.magnitude;stepPhase+=dt*speed*2.6f;
   stepDip.Step(speed>.25f?-.018f*Mathf.Abs(Mathf.Sin(stepPhase)):0,6,.8f,dt);

   // Hit springs.
   if(i.Impulse.sqrMagnitude>1e-6f){
    var hl=Quaternion.Inverse(BodyRoot.rotation)*i.Impulse;
    hitPitch.Kick(-hl.z*130);hitRoll.Kick(hl.x*90);hitYaw.Kick((hl.x>=0?1:-1)*Mathf.Min(60,hl.magnitude*45));
    hitOffset.Kick(new Vector3(hl.x,0,hl.z)*.9f);
   }
   hitPitch.Step(0,5.5f,.32f,dt);hitRoll.Step(0,5.5f,.32f,dt);hitYaw.Step(0,5.5f,.32f,dt);hitOffset.Step(Vector3.zero,4.5f,.45f,dt);

   // Pose frame: root yaw only for now (spin added after the body sample).
   FrameRotation=BodyRoot.rotation;FrameOrigin=BodyRoot.position;
   var headLocal=i.HasTarget?ToLocal(i.TargetHead):new Vector3(0,1.6f,3);
   if(i.HasMirror)mirror.Step(ToLocal(i.MirrorHand),3,1,dt);
   float aim=i.HasTarget?Mathf.Clamp(headLocal.y-ShadeMoves.AimHeight,-.5f,.35f)*.85f:0;

   // Guard poses (dynamic) and the current move on top.
   Vector3 guardEdge;var gSword=GuardSword(i,headLocal,out guardEdge);var gBody=GuardBody(i);var gShield=GuardShieldFixed(i);
   TrackShield(i,dt);
   var tracked=new ShieldPose{W=0,Center=shieldCenter.X,Normal=ShadeMath.SafeNormal(shieldNormal.X,Vector3.forward)};
   var move=ShadeMoves.Get(i.Move,i.Arena);
   if(i.MoveStarted||!hasLast){
    startSword=hasLast?lastSword:gSword;startBody=hasLast?lastBody:gBody;startShield=hasLast?lastShield:Resolve(gShield,tracked);
   }
   SwordPose sword;BodyPose body;ShieldPose shield;
   bool moving=move!=null&&i.MoveTime<move.Length;
   if(move!=null&&(moving||i.Mode==ShadeMode.Dead)){
    float mt=Mathf.Min(i.MoveTime,move.Length);
    var meet=ParryMeet(i,headLocal);
    sword=ShadeMoves.SampleSword(move,mt,startSword,gSword,aim,meet,i.HasThreat);
    body=ShadeMoves.SampleBody(move,mt,startBody,gBody);
    var sh=ShadeMoves.SampleShield(move,mt,startShield,gShield.W>0?gShield:tracked);
    shield=sh.W<1?Blend(tracked,sh):sh;
    // Edge follows the blade's motion through a cut.
    var ahead=ShadeMoves.SampleSword(move,Mathf.Min(move.Length,mt+.02f),startSword,gSword,aim,meet,i.HasThreat);
    var behind=ShadeMoves.SampleSword(move,Mathf.Max(0,mt-.02f),startSword,gSword,aim,meet,i.HasThreat);
    var tipMotion=(ahead.Grip+ahead.Dir)-(behind.Grip+behind.Dir);
    float tipSpeed=tipMotion.magnitude/.04f;
    // Winding up, the edge already turns toward the coming cut so it never rolls over mid-swing.
    var slowEdge=guardEdge;
    if(move.Attack&&mt<move.LiveFrom){
     float st=(move.LiveFrom+move.LiveTo)*.5f;
     var a2=ShadeMoves.SampleSword(move,Mathf.Min(move.Length,st+.02f),startSword,gSword,aim,meet,i.HasThreat);
     var b2=ShadeMoves.SampleSword(move,Mathf.Max(0,st-.02f),startSword,gSword,aim,meet,i.HasThreat);
     var strike=(a2.Grip+a2.Dir)-(b2.Grip+b2.Dir);if(strike.sqrMagnitude>1e-6f)slowEdge=strike.normalized;
    }
    var wantEdge=tipSpeed>1.5f?ShadeMath.Perp(tipMotion,sword.Dir,edge):ShadeMath.Perp(Vector3.Slerp(edge,slowEdge,dt*3),sword.Dir,slowEdge);
    edge=edgeKnown?ShadeMath.Perp(Vector3.Slerp(edge,wantEdge,Mathf.Clamp01(dt*(tipSpeed>1.5f?30:8))),sword.Dir,wantEdge):wantEdge;
   }else{
    sword=gSword;body=gBody;shield=Resolve(gShield,tracked);
    edge=edgeKnown?ShadeMath.Perp(Vector3.Slerp(edge,guardEdge,Mathf.Clamp01(dt*6)),sword.Dir,guardEdge):ShadeMath.Perp(guardEdge,sword.Dir,Vector3.up);
   }
   edgeKnown=true;
   lastSword=sword;lastBody=body;lastShield=shield;hasLast=true;

   // Frame with spin and dip; sword and shield live in this frame.
   float spin=body.Spin;
   var offset=hitOffset.X;offset.y=0;
   float dip=body.Dip+stepDip.X+.020f*Mathf.Sin(i.Time*2.0f+i.Seed)+.010f*Mathf.Sin(i.Time*3.3f+1+i.Seed);
   FrameRotation=BodyRoot.rotation*Quaternion.AngleAxis(spin,Vector3.up);
   FrameOrigin=BodyRoot.position+BodyRoot.rotation*offset+Vector3.up*dip;

   // Whole body: float height, spin, lean.
   var shift=Vector3.up*dip+BodyRoot.rotation*offset;
   SkeletonRoot.localPosition=skeletonRest+(SkeletonRoot.parent!=null?SkeletonRoot.parent.InverseTransformVector(shift):shift);
   ShadeMath.PoseAxes(SkeletonRoot,rest[SkeletonRoot],Vector3.up,BodyRoot.right,BodyRoot.forward,0,spin,0);
   ShadeMath.PoseAxes(SkeletonRoot,SkeletonRoot.localRotation,Up,Right,Fwd,body.Lean+leanPitch.X+hitPitch.X*.35f,0,leanRoll.X+hitRoll.X*.3f);

   // Chest twist/bend/tilt plus breathing and hit snap; footwork sway.
   float sway=2.5f*Mathf.Sin(stepPhase)*Mathf.Clamp01(speed);
   ShadeMath.PoseAxes(Chest,rest[Chest],Up,Right,Fwd,body.Bend+hitPitch.X*.65f,body.Twist+hitYaw.X,body.Tilt+sway+hitRoll.X*.7f);
   // The lower body coils a little against the chest and trails behind motion.
   if(Spine1!=null)ShadeMath.PoseAxes(Spine1,rest[Spine1],Up,Right,Fwd,tailPitch.X*.25f,-body.Twist*.15f,tailRoll.X*.25f);
   if(Low1!=null)ShadeMath.PoseAxes(Low1,rest[Low1],Up,Right,Fwd,tailPitch.X*.45f+3*Mathf.Sin(i.Time*1.3f+i.Seed),0,tailRoll.X*.45f+4*Mathf.Sin(i.Time*1.1f+i.Seed));
   if(Low2!=null)ShadeMath.PoseAxes(Low2,rest[Low2],Up,Right,Fwd,tailPitch.X*.6f+4*Mathf.Sin(i.Time*1.3f-.8f+i.Seed),0,tailRoll.X*.6f+5*Mathf.Sin(i.Time*1.1f-.8f+i.Seed));

   // Head: locked on the challenger, steady while the body moves (predator).
   float lookYaw=0,lookPitch=0;
   if(i.HasTarget&&i.Mode!=ShadeMode.Dormant&&i.Mode!=ShadeMode.Dead){
    var origin=Head.position;var dir=DirToLocal(i.TargetHead-origin);
    lookYaw=Mathf.Clamp(Mathf.Atan2(dir.x,dir.z)*Mathf.Rad2Deg,-80,80);
    lookPitch=Mathf.Clamp(-Mathf.Atan2(dir.y,new Vector2(dir.x,dir.z).magnitude)*Mathf.Rad2Deg,-40,45);
   }else if(i.Mode==ShadeMode.Dormant){lookYaw=8*ShadeNoise.Wave(i.Time*.2f,i.Seed);lookPitch=4*ShadeNoise.Wave(i.Time*.17f,i.Seed+2);}
   headYaw.Step(lookYaw,4.5f,.85f,dt);headPitch.Step(lookPitch,4.5f,.85f,dt);
   float hy=headYaw.X-body.Twist-hitYaw.X,hp=headPitch.X+body.Head-body.Bend-body.Lean-leanPitch.X+hitPitch.X*.4f;
   if(Neck1!=null)ShadeMath.PoseAxes(Neck1,rest[Neck1],Up,Right,Fwd,hp*.3f,hy*.35f,-(body.Tilt+sway)*.3f);
   ShadeMath.PoseAxes(Head,rest[Head],Up,Right,Fwd,hp*.7f,hy*.65f,-(body.Tilt+sway)*.5f);

   // Sword arm: reach the handle, wrist from the blade's frame.
   var swordWorldRot=ShadeMath.FromYX(DirToWorld(sword.Dir),DirToWorld(edge));
   var gripWorld=ToWorld(sword.Grip);
   if(!i.SwordDropped)ReachItem(ClavR,ArmR,ElbowR,ForeR,HandR,fingersR,gripWorld,swordWorldRot*GripRight,ArmPole(sword.Grip,true));
   else HangArm(ArmR,ElbowR,HandR,1);
   // Shield arm.
   var shieldUp=ShadeMath.SafeNormal(DirToWorld(shield.Normal),Fwd);
   var bar=ShadeMath.Perp(Up,shieldUp,Fwd);
   var shieldWorldRot=Quaternion.LookRotation(bar,shieldUp);
   ReachItem(ClavL,ArmL,ElbowL,ForeL,HandL,fingersL,ToWorld(shield.Center)+shieldWorldRot*(ShieldGrip-new Vector3(0,.014f,0)),shieldWorldRot*GripLeft,ArmPole(shield.Center,false));

   fingersR.Apply(i.SwordDropped?.6f:0,i.SwordDropped?0:.92f);fingersL.Apply(0,.85f);
   eyes.Apply();

   // Gear placed from the hands as they ended up (IK may fall short).
   SwordRotation=fingersR.PalmRotation*Quaternion.Inverse(GripRight);
   SwordPosition=fingersR.PalmPosition-SwordRotation*SwordGrip;
   BladeStart=SwordPosition+SwordRotation*new Vector3(0,BladeFrom,0);BladeEnd=SwordPosition+SwordRotation*new Vector3(0,BladeTo,0);
   ShieldRotation=fingersL.PalmRotation*Quaternion.Inverse(GripLeft);
   var shieldRoot=fingersL.PalmPosition-ShieldRotation*ShieldGrip;
   ShieldCenter=shieldRoot+ShieldRotation*ShieldFace;ShieldNormal=ShieldRotation*Vector3.up;
   ShieldRootPosition=shieldRoot;
  }
  internal Vector3 ShieldRootPosition;

  static ShieldPose Resolve(ShieldPose fixedPose,ShieldPose tracked){return fixedPose.W>0?fixedPose:tracked;}
  static ShieldPose Blend(ShieldPose tracked,ShieldPose authored){
   float w=authored.W;return new ShieldPose{W=w,Center=Vector3.Lerp(tracked.Center,authored.Center,w),Normal=ShadeMoves.Slerp(tracked.Normal,authored.Normal,w)};
  }

  // Where the parry meets the incoming weapon: blade across its path in front of him.
  SwordPose ParryMeet(Input i,Vector3 headLocal){
   var c=i.HasThreat?ToLocal(i.Threat+i.ThreatVelocity*.08f):headLocal;
   c.y=Mathf.Clamp(c.y,1.05f,1.85f);c.x=Mathf.Clamp(c.x,-.35f,.45f);c.z=Mathf.Clamp(c.z,.45f,.75f);
   var incoming=i.HasThreat?DirToLocal(i.ThreatVelocity):Vector3.down;
   var across=ShadeMath.Perp(Vector3.Cross(incoming.sqrMagnitude>.01f?incoming.normalized:Vector3.down,Vector3.forward),Vector3.forward,new Vector3(-.6f,.8f,0));
   if(across.y<0)across=-across;
   var grip=c-across*.45f;grip.z=Mathf.Clamp(grip.z,.20f,.55f);grip.y=Mathf.Clamp(grip.y,1.0f,1.75f);
   return new SwordPose{Grip=grip,Dir=ShadeMath.SafeNormal(c-grip+Vector3.forward*.1f,new Vector3(-.6f,.75f,.3f).normalized)};
  }

  // Elbow direction: out and down for most poses, out and forward when the hand is high.
  Vector3 ArmPole(Vector3 targetLocal,bool right){
   float side=right?1:-1;var shoulder=new Vector3(.18f*side,1.44f,-.04f);var rel=targetLocal-shoulder;
   float high=Mathf.Clamp01((rel.y+.05f)/.45f);float across=Mathf.Clamp01(-rel.x*side/.35f);
   var pole=new Vector3(side*(1-.4f*across),-(1-high)*.9f+high*.15f,-.25f*(1-high)+.35f*across+.25f*high);
   return DirToWorld(pole.normalized);
  }

  void ReachItem(Transform clavicle,Transform upper,Transform lower,Transform fore,Transform wrist,ShadeHand fingers,Vector3 palmTarget,Quaternion palmRotation,Vector3 pole){
   if(upper==null||lower==null||wrist==null)return;
   // Wrist rotation that puts the palm frame on palmRotation, and the wrist position that puts the palm centre on the target.
   var wristRot=palmRotation*Quaternion.Inverse(fingers.PalmFrame);
   var wristTarget=palmTarget-wristRot*Vector3.Scale(fingers.PalmOffset,wrist.lossyScale);
   // Clavicle shrugs toward far or high targets.
   if(clavicle!=null){
    float upperLen=Vector3.Distance(upper.position,lower.position),lowerLen=Vector3.Distance(lower.position,wrist.position);
    var to=wristTarget-upper.position;float reach=to.magnitude/(upperLen+lowerLen);
    float amount=Mathf.Clamp01((reach-.85f)/.25f)*12f+Mathf.Clamp01(Vector3.Dot(to.normalized,Up))*8f;
    if(amount>.1f){var axis=Vector3.Cross(upper.position-clavicle.position,to);if(axis.sqrMagnitude>1e-6f)clavicle.rotation=Quaternion.AngleAxis(amount,axis.normalized)*clavicle.rotation;}
   }
   ShadeMath.Reach(upper,lower,wrist,wristTarget,pole);
   wrist.rotation=wristRot;
   // Share the forearm roll with the twist bone so the skin does not candy-wrap.
   if(fore!=null&&rest.ContainsKey(wrist)){
    var axis=(wrist.position-fore.position);if(axis.sqrMagnitude>1e-6f){
     axis.Normalize();
     // Twist of the wrist about the forearm axis, measured from where the wrist would sit with no local change.
     var unturned=fore.rotation*rest[wrist];var delta=wristRot*Quaternion.Inverse(unturned);
     float twist=TwistAngle(delta,axis);
     fore.rotation=Quaternion.AngleAxis(twist*.5f,axis)*fore.rotation;wrist.rotation=wristRot;
    }
   }
  }
  static float TwistAngle(Quaternion q,Vector3 axis){
   var r=new Vector3(q.x,q.y,q.z);var p=Vector3.Project(r,axis);var tw=new Quaternion(p.x,p.y,p.z,q.w);
   float m=Mathf.Sqrt(tw.x*tw.x+tw.y*tw.y+tw.z*tw.z+tw.w*tw.w);if(m<1e-6f)return 0;
   tw.x/=m;tw.y/=m;tw.z/=m;tw.w/=m;
   float angle=2*Mathf.Acos(Mathf.Clamp(tw.w,-1,1))*Mathf.Rad2Deg;if(Vector3.Dot(new Vector3(tw.x,tw.y,tw.z),axis)<0)angle=-angle;
   if(angle>180)angle-=360;if(angle<-180)angle+=360;return angle;
  }
  void HangArm(Transform arm,Transform elbow,Transform wrist,float side){
   if(arm==null||elbow==null||wrist==null)return;
   var target=arm.position-Up*.50f+Right*(side*.06f)+Fwd*.05f;
   ShadeMath.Reach(arm,elbow,wrist,target,-Fwd+Right*side*.2f);
  }

  internal Vector3 PalmRight {get{return fingersR.PalmPosition;}}
  internal Vector3 PalmLeft {get{return fingersL.PalmPosition;}}
 }
}
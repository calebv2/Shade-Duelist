using System;
using UnityEngine;

namespace ShadeDuelistMod {
 internal enum MoveKind : byte {
  None=0,Cleave=1,Rising=2,Sweep=3,Backhand=4,Crown=5,Thrust=6,Bash=7,Leap=8,DashCut=9,Whirl=10,
  Parry=11,Riposte=12,Recoil=13,Stagger=14,GuardBreak=15,Backstep=16,Sidestep=17,
  Death=18,Rise=19,Awaken=20,Taunt=21,Flinch=22,
  Reap=23,Lunge=24,Rush=25,Burst=26
 }
 [Flags] internal enum KeyFlag : byte {None=0,Start=1,Guard=2,Aim=4,Rel=8,Stop=16,ParryMeet=32}
 internal enum Cue : byte {None=0,Whoosh=1,HeavyWhoosh=2,Dust=3,Slam=4,Alert=5,Materialize=6,Dematerialize=7,DropSword=8,Grunt=9,Charge=10,Shockwave=11}
 internal enum HitKind : byte {Slash=0,Pierce=1,Blunt=2}

 internal struct SwordKey {internal float T;internal Vector3 Grip,Dir;internal KeyFlag Flags;internal EaseKind Ease;}
 internal struct BodyKey {internal float T;internal float Twist,Bend,Tilt,Lean,Dip,Spin,Head;internal KeyFlag Flags;internal EaseKind Ease;}
 internal struct ShieldKey {internal float T;internal float W;internal Vector3 Center,Normal;internal KeyFlag Flags;internal EaseKind Ease;}
 internal struct CueKey {internal float T;internal Cue Cue;}

 // Body frame for every pose below: origin at the Shade's feet, +Z where he
 // faces, +Y up, +X his right. Sword pose = where the palm grips the handle
 // and which way the blade points. Body channels in degrees / metres:
 //  Twist  chest yaw (+ turns the chest right: right shoulder back)
 //  Bend   chest pitch (+ forward)       Tilt  chest roll (+ right shoulder up)
 //  Lean   whole-body pitch (+ forward)  Dip   body height offset
 //  Spin   whole-body yaw offset         Head  extra head pitch (+ bows)
 internal struct SwordPose {internal Vector3 Grip,Dir;}
 internal struct BodyPose {internal float Twist,Bend,Tilt,Lean,Dip,Spin,Head;}
 internal struct ShieldPose {internal float W;internal Vector3 Center,Normal;}

 internal sealed class MoveDef {
  internal MoveKind Kind;internal float Length;
  internal float LiveFrom=-1,LiveTo=-1;       // blade (or shield) can hurt in this window
  internal float LockAt=-1;                   // facing stops tracking the target from here
  internal float BranchAt=-1;                 // next combo move may start from here
  internal float ArmorFrom=-1,ArmorTo=-1;     // hits do not interrupt in this window
  internal float Damage;internal HitKind Hit;internal bool ShieldLive;
  internal float Lunge,LungeFrom,LungeTo;     // root motion forward (server turns it into a segment)
  internal float MinRange,MaxRange,Cooldown;  // server: when he may choose it
  internal bool Attack;
  internal SwordKey[] Sword=new SwordKey[0];internal BodyKey[] Body=new BodyKey[0];internal ShieldKey[] Shield=new ShieldKey[0];internal CueKey[] Cues=new CueKey[0];
  internal MoveDef ArenaCopy(){return (MoveDef)MemberwiseClone();}
  internal bool Live(float t){return t>=LiveFrom&&t<=LiveTo&&LiveFrom>=0;}
  internal bool Armored(float t){return ArmorFrom>=0&&t>=ArmorFrom&&t<=ArmorTo;}
 }

 internal static partial class ShadeMoves {
  // A held weapon only turns his blade when it is swung into it at least this fast (m/s); a weapon
  // that is just held up gets beaten aside. His heavy blows (Crown, Leap, Dash cut, Whirl) need a shield.
  internal const float ParrySpeed=1.8f;
  internal static bool Heavy(MoveDef d){return d!=null&&d.ArmorFrom>=0;}
  // Burst: the energy he lets out against a challenger who keeps getting behind him. It throws them back and hurts
  // like one of his cuts (percent of max health at his feet, less at the edge of the ring). Shields don't stop it.
  internal const float BurstAt=.46f,BurstRadius=3.6f,BurstDamage=13.5f,BurstEdge=.65f;
  internal static float BurstHurt(float distance){if(distance>BurstRadius)return 0f;return BurstDamage*Mathf.Lerp(1f,BurstEdge,Mathf.Clamp01(distance/BurstRadius));}
  // Facing, the same on the server and on every client (a factor on his turn rate): he turns freely
  // until a blow locks, keeps following slowly while the blade is live, and holds his line in the
  // follow-through. Gap closers keep a straight line once they launch. A challenger behind his
  // shoulder is turned on faster.
  internal static float TurnScale(MoveDef def,float t,float off){
   float k=Mathf.Abs(off)>80f?1.6f:1f;
   if(def==null||!def.Attack||t>=def.Length||def.LockAt<0||t<def.LockAt)return k;
   if(def.Kind==MoveKind.Lunge||def.Kind==MoveKind.Rush||def.Kind==MoveKind.DashCut||def.Kind==MoveKind.Leap)return 0f;
   return t<=def.LiveTo?.3f:0f;
  }
  internal const float AimHeight=1.70f;   // target head height the keys are authored for
  internal const float RushLaunch=.40f;   // Rush: the server starts the charge here (move time)
  static readonly MoveDef[] defs=new MoveDef[32];
  internal static MoveDef Get(MoveKind k){var d=(int)k<defs.Length?defs[(int)k]:null;return d;}
  internal static bool IsAttack(MoveKind k){var d=Get(k);return d!=null&&d.Attack;}

  // ------------------------------------------------------------ authoring helpers
  static Vector3 V(float x,float y,float z){return new Vector3(x,y,z);}
  static SwordKey S(float t,Vector3 grip,Vector3 dir,KeyFlag f=KeyFlag.None,EaseKind e=EaseKind.Linear){return new SwordKey{T=t,Grip=grip,Dir=dir.normalized,Flags=f,Ease=e};}
  static SwordKey SStart(){return new SwordKey{T=0,Flags=KeyFlag.Start|KeyFlag.Stop};}
  static SwordKey SGuard(float t,EaseKind e=EaseKind.Smooth){return new SwordKey{T=t,Flags=KeyFlag.Guard|KeyFlag.Stop,Ease=e};}
  static SwordKey SRel(float t,Vector3 offset,Vector3 euler,EaseKind e=EaseKind.Out){return new SwordKey{T=t,Grip=offset,Dir=euler,Flags=KeyFlag.Rel|KeyFlag.Stop,Ease=e};}
  static BodyKey B(float t,float twist,float bend,float tilt=0,float lean=0,float dip=0,float spin=0,float head=0,KeyFlag f=KeyFlag.None,EaseKind e=EaseKind.Linear){
   return new BodyKey{T=t,Twist=twist,Bend=bend,Tilt=tilt,Lean=lean,Dip=dip,Spin=spin,Head=head,Flags=f,Ease=e};}
  static BodyKey BStart(){return new BodyKey{T=0,Flags=KeyFlag.Start|KeyFlag.Stop};}
  static BodyKey BGuard(float t,EaseKind e=EaseKind.Smooth){return new BodyKey{T=t,Flags=KeyFlag.Guard|KeyFlag.Stop,Ease=e};}
  static ShieldKey H(float t,float w,Vector3 center,Vector3 normal,KeyFlag f=KeyFlag.None,EaseKind e=EaseKind.Linear){return new ShieldKey{T=t,W=w,Center=center,Normal=normal.normalized,Flags=f,Ease=e};}
  static ShieldKey HStart(){return new ShieldKey{T=0,Flags=KeyFlag.Start|KeyFlag.Stop};}
  static ShieldKey HGuard(float t,EaseKind e=EaseKind.Smooth){return new ShieldKey{T=t,Flags=KeyFlag.Guard|KeyFlag.Stop,Ease=e};}
  static CueKey C(float t,Cue c){return new CueKey{T=t,Cue=c};}
  const KeyFlag Stop=KeyFlag.Stop,Aim=KeyFlag.Aim;
  static void Add(MoveDef d){defs[(int)d.Kind]=d;}

  static ShadeMoves(){
   // ---- Cleave: descending diagonal forehand, right shoulder to left hip.
   Add(new MoveDef{Kind=MoveKind.Cleave,Attack=true,Length=1.05f,LiveFrom=.37f,LiveTo=.54f,LockAt=.33f,BranchAt=.58f,Damage=3,Hit=HitKind.Slash,
    Lunge=.55f,LungeFrom=.27f,LungeTo=.50f,MinRange=1.1f,MaxRange=2.7f,
    Sword=new[]{SStart(),
     S(.30f,V(.28f,1.71f,-.04f),V(.35f,.36f,-.87f),Stop|Aim,EaseKind.Smooth),
     S(.38f,V(.31f,1.73f,.16f),V(.66f,.66f,.36f),Aim),
     S(.43f,V(.18f,1.53f,.47f),V(.10f,.14f,.98f),Aim),
     S(.48f,V(-.01f,1.30f,.50f),V(-.46f,-.44f,.77f),Aim),
     S(.56f,V(-.12f,1.11f,.34f),V(-.70f,-.69f,.18f),Aim),
     S(.66f,V(-.14f,1.09f,.30f),V(-.72f,-.66f,.10f),Stop|Aim,EaseKind.Out),
     SGuard(1.05f)},
    Body=new[]{BStart(),B(.30f,34,-4,6,-3,-.02f,0,0,Stop,EaseKind.Smooth),B(.45f,-8,8,-4,6,-.06f),B(.56f,-26,12,-8,8,-.08f),B(.66f,-28,12,-8,7,-.08f,0,0,Stop,EaseKind.Out),BGuard(1.05f)},
    Shield=new[]{HStart(),H(.30f,.55f,V(-.22f,1.24f,.32f),V(.15f,0,1f),Stop,EaseKind.Smooth),H(.50f,.8f,V(-.30f,1.13f,.12f),V(-.55f,0,.84f),Stop,EaseKind.Smooth),HGuard(1.05f)},
    Cues=new[]{C(.34f,Cue.Whoosh)}});

   // ---- Rising: ascending diagonal backhand, left hip to right shoulder.
   Add(new MoveDef{Kind=MoveKind.Rising,Attack=true,Length=.95f,LiveFrom=.30f,LiveTo=.48f,LockAt=.24f,BranchAt=.54f,Damage=2.5f,Hit=HitKind.Slash,
    Lunge=.35f,LungeFrom=.18f,LungeTo=.42f,MinRange=1.0f,MaxRange=2.4f,
    Sword=new[]{SStart(),
     S(.22f,V(-.15f,1.06f,.30f),V(-.70f,-.70f,-.12f),Stop|Aim,EaseKind.Smooth),
     S(.32f,V(-.07f,1.18f,.46f),V(-.50f,-.48f,.72f),Aim),
     S(.38f,V(.10f,1.36f,.52f),V(0f,.05f,1f),Aim),
     S(.44f,V(.26f,1.55f,.42f),V(.54f,.55f,.64f),Aim),
     S(.52f,V(.31f,1.69f,.22f),V(.70f,.71f,0f),Stop|Aim,EaseKind.Out),
     SGuard(.95f)},
    Body=new[]{BStart(),B(.22f,-30,10,-6,6,-.08f,0,0,Stop,EaseKind.Smooth),B(.40f,0,4,0,4,-.04f),B(.52f,20,-4,5,0,0,0,0,Stop,EaseKind.Out),BGuard(.95f)},
    Shield=new[]{HStart(),H(.22f,.6f,V(-.12f,1.30f,.22f),V(.4f,.1f,.9f),Stop,EaseKind.Smooth),H(.50f,.5f,V(-.28f,1.22f,.30f),V(-.1f,0,1f),Stop),HGuard(.95f)},
    Cues=new[]{C(.27f,Cue.Whoosh)}});

   // ---- Sweep: flat forehand, right to left at chest height.
   Add(new MoveDef{Kind=MoveKind.Sweep,Attack=true,Length=1.0f,LiveFrom=.40f,LiveTo=.57f,LockAt=.36f,BranchAt=.62f,Damage=2.5f,Hit=HitKind.Slash,
    Lunge=.45f,LungeFrom=.28f,LungeTo=.50f,MinRange=1.1f,MaxRange=2.6f,
    Sword=new[]{SStart(),
     S(.30f,V(.41f,1.42f,-.05f),V(.17f,.03f,-.98f),Stop|Aim,EaseKind.Smooth),
     S(.39f,V(.42f,1.42f,.10f),V(.94f,.14f,-.34f),Aim),
     S(.44f,V(.34f,1.40f,.38f),V(.77f,.11f,.64f),Aim),
     S(.48f,V(.12f,1.38f,.52f),V(0f,0f,1f),Aim),
     S(.53f,V(-.12f,1.36f,.44f),V(-.77f,-.05f,.64f),Aim),
     S(.62f,V(-.24f,1.34f,.24f),V(-.99f,-.05f,.09f),Stop|Aim,EaseKind.Out),
     SGuard(1.0f)},
    Body=new[]{BStart(),B(.30f,40,-2,-3,-2,-.03f,0,0,Stop,EaseKind.Smooth),B(.48f,0,6,0,6,-.06f),B(.62f,-35,8,2,5,-.06f,0,0,Stop,EaseKind.Out),BGuard(1.0f)},
    Shield=new[]{HStart(),H(.30f,.6f,V(-.18f,1.28f,.36f),V(.2f,0,1f),Stop,EaseKind.Smooth),H(.55f,.8f,V(-.32f,1.15f,.08f),V(-.6f,0,.8f),Stop,EaseKind.Smooth),HGuard(1.0f)},
    Cues=new[]{C(.37f,Cue.Whoosh)}});

   // ---- Backhand: flat, left to right.
   Add(new MoveDef{Kind=MoveKind.Backhand,Attack=true,Length=.95f,LiveFrom=.32f,LiveTo=.49f,LockAt=.28f,BranchAt=.55f,Damage=2.5f,Hit=HitKind.Slash,
    Lunge=.40f,LungeFrom=.20f,LungeTo=.42f,MinRange=1.0f,MaxRange=2.5f,
    Sword=new[]{SStart(),
     S(.26f,V(-.17f,1.38f,.22f),V(-.97f,.12f,-.20f),Stop|Aim,EaseKind.Smooth),
     S(.34f,V(-.10f,1.39f,.42f),V(-.70f,.05f,.70f),Aim),
     S(.39f,V(.10f,1.40f,.52f),V(0f,.02f,1f),Aim),
     S(.44f,V(.30f,1.42f,.40f),V(.70f,.05f,.70f),Aim),
     S(.52f,V(.42f,1.44f,.15f),V(.98f,.08f,-.15f),Stop|Aim,EaseKind.Out),
     SGuard(.95f)},
    Body=new[]{BStart(),B(.26f,-40,4,4,2,-.04f,0,0,Stop,EaseKind.Smooth),B(.39f,0,6,0,5,-.06f),B(.52f,35,2,-3,3,-.04f,0,0,Stop,EaseKind.Out),BGuard(.95f)},
    Shield=new[]{HStart(),H(.26f,.7f,V(-.34f,1.15f,.06f),V(-.6f,0,.8f),Stop,EaseKind.Smooth),H(.50f,.5f,V(-.20f,1.28f,.36f),V(.2f,0,1f),Stop),HGuard(.95f)},
    Cues=new[]{C(.29f,Cue.Whoosh)}});

   // ---- Crown: big vertical overhead, telegraphed, can't be interrupted once raised.
   Add(new MoveDef{Kind=MoveKind.Crown,Attack=true,Length=1.30f,LiveFrom=.53f,LiveTo=.67f,LockAt=.46f,BranchAt=.86f,ArmorFrom=.36f,ArmorTo=.66f,Damage=4,Hit=HitKind.Slash,
    Lunge=.50f,LungeFrom=.40f,LungeTo=.60f,MinRange=1.1f,MaxRange=2.6f,
    Sword=new[]{SStart(),
     S(.42f,V(.10f,1.97f,-.06f),V(.05f,.35f,-.94f),Stop,EaseKind.Smooth),
     S(.52f,V(.08f,1.95f,.18f),V(.02f,.98f,.20f)),
     S(.57f,V(.05f,1.72f,.44f),V(0f,.30f,.95f),Aim),
     S(.61f,V(.03f,1.42f,.55f),V(0f,-.45f,.89f),Aim),
     S(.68f,V(.02f,1.10f,.45f),V(0f,-.94f,.33f),Stop|Aim,EaseKind.Out),
     S(.86f,V(.02f,1.08f,.44f),V(0f,-.95f,.31f),Stop|Aim),
     SGuard(1.30f)},
    Body=new[]{BStart(),B(.42f,10,-10,0,-6,.05f,0,-6,Stop,EaseKind.Smooth),B(.61f,0,18,0,10,-.12f),B(.68f,-2,20,0,9,-.14f,0,0,Stop,EaseKind.Out),B(.86f,-2,20,0,8,-.14f,0,0,Stop),BGuard(1.30f)},
    Shield=new[]{HStart(),H(.42f,.6f,V(-.26f,1.38f,.30f),V(.1f,.1f,1f),Stop,EaseKind.Smooth),H(.66f,.8f,V(-.32f,1.08f,.18f),V(-.5f,-.1f,.85f),Stop,EaseKind.Smooth),HGuard(1.30f)},
    Cues=new[]{C(.10f,Cue.Charge),C(.52f,Cue.HeavyWhoosh)}});

   // ---- Thrust: chambered stab to the chest.
   Add(new MoveDef{Kind=MoveKind.Thrust,Attack=true,Length=.85f,LiveFrom=.31f,LiveTo=.46f,LockAt=.27f,BranchAt=.50f,Damage=3,Hit=HitKind.Pierce,
    Lunge=.70f,LungeFrom=.28f,LungeTo=.42f,MinRange=1.3f,MaxRange=3.0f,
    Sword=new[]{SStart(),
     S(.24f,V(.22f,1.36f,-.12f),V(-.08f,.02f,1f),Stop|Aim,EaseKind.Smooth),
     S(.30f,V(.23f,1.37f,-.15f),V(-.08f,.02f,1f),Stop|Aim,EaseKind.Linear),
     S(.38f,V(.10f,1.40f,.56f),V(-.04f,0f,1f),Stop|Aim,EaseKind.InHard),
     S(.50f,V(.10f,1.40f,.58f),V(-.04f,0f,1f),Stop|Aim,EaseKind.Linear),
     SGuard(.85f)},
    Body=new[]{BStart(),B(.24f,30,-2,0,-2,-.02f,0,0,Stop,EaseKind.Smooth),B(.30f,32,-2,0,-3,-.03f,0,0,Stop),B(.38f,-20,10,0,10,-.08f,0,0,Stop,EaseKind.InHard),B(.50f,-20,10,0,9,-.08f,0,0,Stop),BGuard(.85f)},
    Shield=new[]{HStart(),H(.24f,.7f,V(-.10f,1.26f,.40f),V(.2f,0,1f),Stop,EaseKind.Smooth),H(.40f,.8f,V(-.34f,1.16f,.06f),V(-.7f,0,.7f),Stop,EaseKind.OutHard),HGuard(.85f)},
    Cues=new[]{C(.31f,Cue.Whoosh)}});

   // ---- Riposte: thrust with no chamber, straight after a parry or block.
   Add(new MoveDef{Kind=MoveKind.Riposte,Attack=true,Length=.65f,LiveFrom=.11f,LiveTo=.26f,LockAt=.06f,BranchAt=.30f,Damage=3,Hit=HitKind.Pierce,
    Lunge=.50f,LungeFrom=.06f,LungeTo=.20f,MinRange=0.6f,MaxRange=2.6f,
    Sword=new[]{SStart(),
     S(.08f,V(.20f,1.38f,.02f),V(-.06f,.02f,1f),Stop|Aim,EaseKind.Smooth),
     S(.19f,V(.10f,1.40f,.57f),V(-.04f,0f,1f),Stop|Aim,EaseKind.InHard),
     S(.30f,V(.10f,1.40f,.58f),V(-.04f,0f,1f),Stop|Aim),
     SGuard(.65f)},
    Body=new[]{BStart(),B(.08f,20,0,0,0,-.02f,0,0,Stop,EaseKind.Smooth),B(.19f,-20,10,0,10,-.08f,0,0,Stop,EaseKind.InHard),B(.30f,-18,9,0,8,-.07f,0,0,Stop),BGuard(.65f)},
    Cues=new[]{C(.10f,Cue.Whoosh)}});

   // ---- Bash: shield punch to break a turtle. 0.4.0: he steps in further, so it reaches from his usual measure.
   Add(new MoveDef{Kind=MoveKind.Bash,Attack=true,Length=.90f,LiveFrom=.27f,LiveTo=.41f,LockAt=.22f,BranchAt=.46f,Damage=1.5f,Hit=HitKind.Blunt,ShieldLive=true,
    Lunge=1.0f,LungeFrom=.14f,LungeTo=.36f,MinRange=0.6f,MaxRange=2.3f,Cooldown=4,
    Sword=new[]{SStart(),S(.25f,V(.32f,1.62f,-.06f),V(.2f,.6f,-.75f),Stop,EaseKind.Smooth),S(.60f,V(.32f,1.62f,-.04f),V(.2f,.6f,-.75f),Stop),SGuard(.90f)},
    Body=new[]{BStart(),B(.22f,-15,4,0,0,-.03f,0,0,Stop,EaseKind.Smooth),B(.34f,30,12,0,12,-.08f,0,0,Stop,EaseKind.InHard),B(.48f,30,10,0,10,-.07f,0,0,Stop),BGuard(.90f)},
    Shield=new[]{HStart(),H(.22f,1,V(-.10f,1.25f,.15f),V(.3f,0,.95f),Stop,EaseKind.Smooth),H(.34f,1,V(0f,1.32f,.66f),V(0,.05f,1f),Stop,EaseKind.InHard),H(.48f,1,V(0f,1.32f,.64f),V(0,.05f,1f),Stop),HGuard(.90f)},
    Cues=new[]{C(.28f,Cue.Grunt)}});

   // ---- Leap: crouch, jump (server moves him on an arc), overhead slam, shockwave.
   Add(new MoveDef{Kind=MoveKind.Leap,Attack=true,Length=1.75f,LiveFrom=.90f,LiveTo=1.10f,LockAt=.30f,ArmorFrom=.30f,ArmorTo=1.10f,Damage=5,Hit=HitKind.Slash,
    Lunge=0,MinRange=4f,MaxRange=7.5f,Cooldown=12,
    Sword=new[]{SStart(),
     S(.35f,V(.28f,1.28f,-.20f),V(.30f,.20f,-.93f),Stop,EaseKind.Smooth),
     S(.55f,V(.12f,1.95f,0f),V(.05f,.60f,-.80f)),
     S(.85f,V(.08f,2.00f,.10f),V(0f,.95f,.30f),Stop),
     S(.98f,V(.04f,1.30f,.55f),V(0f,-.50f,.86f),KeyFlag.None),
     S(1.05f,V(.02f,.95f,.50f),V(0f,-.97f,.25f),Stop,EaseKind.Linear),
     S(1.35f,V(.02f,.95f,.50f),V(0f,-.97f,.25f),Stop),
     SGuard(1.75f)},
    Body=new[]{BStart(),B(.35f,10,14,0,10,-.30f,0,0,Stop,EaseKind.Smooth),B(.55f,0,-8,0,-5,0f),B(.85f,0,-6,0,-4,0f,0,0,Stop),B(1.05f,0,25,0,12,-.25f,0,0,Stop,EaseKind.InHard),B(1.35f,0,24,0,10,-.24f,0,0,Stop),BGuard(1.75f)},
    Shield=new[]{HStart(),H(.35f,.8f,V(-.30f,1.10f,.20f),V(-.3f,-.2f,.9f),Stop,EaseKind.Smooth),H(.85f,.8f,V(-.42f,1.45f,.05f),V(-.8f,.2f,.5f),Stop),H(1.05f,.8f,V(-.36f,1.0f,.20f),V(-.6f,-.2f,.75f),Stop),HGuard(1.75f)},
    Cues=new[]{C(.05f,Cue.Charge),C(.36f,Cue.Dematerialize),C(.92f,Cue.HeavyWhoosh),C(1.05f,Cue.Slam)}});

   // ---- DashCut: shadow-step past the target with a flat cut (server moves him).
   Add(new MoveDef{Kind=MoveKind.DashCut,Attack=true,Length=1.25f,LiveFrom=.36f,LiveTo=.55f,LockAt=.26f,ArmorFrom=.28f,ArmorTo=.55f,Damage=3,Hit=HitKind.Slash,
    Lunge=0,MinRange=3.2f,MaxRange=6.0f,Cooldown=8,
    Sword=new[]{SStart(),
     S(.28f,V(-.20f,1.30f,.20f),V(-.90f,0f,-.40f),Stop,EaseKind.Smooth),
     S(.40f,V(.20f,1.38f,.32f),V(.70f,.05f,.70f)),
     S(.48f,V(.42f,1.40f,.05f),V(.96f,.05f,-.27f)),
     S(.60f,V(.40f,1.35f,-.20f),V(.60f,-.20f,-.77f),Stop,EaseKind.Out),
     S(.80f,V(.38f,1.33f,-.18f),V(.60f,-.20f,-.77f),Stop),
     SGuard(1.25f)},
    Body=new[]{BStart(),B(.28f,-45,6,0,8,-.10f,0,0,Stop,EaseKind.Smooth),B(.40f,0,8,0,18,-.08f),B(.60f,40,6,0,10,-.06f,0,0,Stop,EaseKind.Out),B(.80f,38,4,0,4,-.04f,0,0,Stop),BGuard(1.25f)},
    Shield=new[]{HStart(),H(.28f,.8f,V(-.25f,1.22f,.30f),V(0,0,1f),Stop,EaseKind.Smooth),H(.60f,.8f,V(-.36f,1.10f,-.04f),V(-.8f,0,.4f),Stop),HGuard(1.25f)},
    Cues=new[]{C(.27f,Cue.Dematerialize),C(.38f,Cue.Whoosh)}});

   // ---- Whirl: full spin with the blade out flat.
   Add(new MoveDef{Kind=MoveKind.Whirl,Attack=true,Length=1.20f,LiveFrom=.40f,LiveTo=.86f,LockAt=.28f,ArmorFrom=.36f,ArmorTo=.86f,Damage=3,Hit=HitKind.Slash,
    Lunge=.40f,LungeFrom=.30f,LungeTo=.80f,MinRange=0.7f,MaxRange=2.3f,Cooldown=7,
    Sword=new[]{SStart(),
     S(.28f,V(-.15f,1.35f,.25f),V(-.95f,.05f,.30f),Stop,EaseKind.Smooth),
     S(.40f,V(.36f,1.38f,.25f),V(.95f,.05f,.30f)),
     S(.80f,V(.36f,1.38f,.25f),V(.95f,.05f,.30f)),
     S(.92f,V(.30f,1.36f,.08f),V(.80f,0f,-.60f),Stop,EaseKind.Out),
     SGuard(1.20f)},
    Body=new[]{BStart(),B(.28f,-45,4,0,2,-.04f,0,0,Stop,EaseKind.Smooth),B(.40f,10,6,0,6,-.08f,40,0),B(.80f,10,6,0,6,-.08f,345),B(.92f,15,4,0,3,-.05f,380,0,Stop,EaseKind.Out),B(1.20f,8,0,0,0,0,360,0,KeyFlag.Guard|Stop,EaseKind.Smooth)},
    Shield=new[]{HStart(),H(.28f,.8f,V(-.15f,1.28f,.25f),V(.3f,0,.95f),Stop,EaseKind.Smooth),H(.40f,.9f,V(-.30f,1.20f,.00f),V(-.9f,0,.1f),Stop),H(.92f,.9f,V(-.30f,1.20f,.00f),V(-.9f,0,.1f),Stop),HGuard(1.20f)},
    Cues=new[]{C(.38f,Cue.HeavyWhoosh),C(.62f,Cue.Whoosh)}});

   // ---- Burst: he gathers low, then spins once with the blade out and lets out a ring of energy.
   // Not a blow: nothing is live, and nothing interrupts it.
   Add(new MoveDef{Kind=MoveKind.Burst,Attack=false,Length=1.25f,ArmorFrom=0f,ArmorTo=1.25f,
    Sword=new[]{SStart(),
     S(.30f,V(-.20f,1.05f,.10f),V(-.90f,-.15f,-.40f),Stop,EaseKind.Smooth),
     S(.44f,V(.40f,1.32f,.22f),V(.97f,.02f,.24f)),
     S(.82f,V(.40f,1.32f,.22f),V(.97f,.02f,.24f)),
     S(.96f,V(.32f,1.40f,.10f),V(.80f,.30f,-.50f),Stop,EaseKind.Out),
     SGuard(1.25f)},
    Body=new[]{BStart(),B(.30f,-55,14,0,6,-.20f,0,8,Stop,EaseKind.Smooth),B(.44f,10,4,0,2,-.06f,50,0),B(.82f,10,2,0,0,-.04f,340,-4),B(.96f,12,0,0,0,-.02f,372,0,Stop,EaseKind.Out),B(1.25f,8,0,0,0,0,360,0,KeyFlag.Guard|Stop,EaseKind.Smooth)},
    Shield=new[]{HStart(),H(.30f,.9f,V(-.10f,1.05f,.28f),V(.2f,-.1f,.97f),Stop,EaseKind.Smooth),H(.44f,.9f,V(-.34f,1.22f,.02f),V(-.95f,0,.1f),Stop),H(.96f,.9f,V(-.34f,1.22f,.02f),V(-.95f,0,.1f),Stop),HGuard(1.25f)},
    Cues=new[]{C(.04f,Cue.Charge),C(.40f,Cue.HeavyWhoosh)}});

   // ---- Reap: low flat forehand at the hips, under a shield that is held high.
   Add(new MoveDef{Kind=MoveKind.Reap,Attack=true,Length=1.0f,LiveFrom=.38f,LiveTo=.56f,LockAt=.34f,BranchAt=.62f,Damage=2.5f,Hit=HitKind.Slash,
    Lunge=.50f,LungeFrom=.26f,LungeTo=.48f,MinRange=1.1f,MaxRange=2.5f,
    Sword=new[]{SStart(),
     S(.28f,V(.44f,1.12f,-.08f),V(.30f,-.18f,-.94f),Stop,EaseKind.Smooth),
     S(.38f,V(.44f,1.02f,.10f),V(.93f,-.22f,-.30f)),
     S(.43f,V(.34f,.96f,.38f),V(.76f,-.20f,.62f)),
     S(.48f,V(.12f,.93f,.52f),V(0f,-.16f,.99f)),
     S(.53f,V(-.12f,.94f,.44f),V(-.76f,-.14f,.63f)),
     S(.62f,V(-.26f,.98f,.24f),V(-.98f,-.10f,.10f),Stop,EaseKind.Out),
     SGuard(1.0f)},
    Body=new[]{BStart(),B(.28f,38,6,-4,2,-.10f,0,4,Stop,EaseKind.Smooth),B(.48f,0,16,0,10,-.22f,0,2),B(.62f,-34,16,3,8,-.20f,0,0,Stop,EaseKind.Out),BGuard(1.0f)},
    Shield=new[]{HStart(),H(.28f,.7f,V(-.18f,1.34f,.34f),V(.2f,.1f,1f),Stop,EaseKind.Smooth),H(.55f,.8f,V(-.30f,1.24f,.10f),V(-.55f,.1f,.83f),Stop,EaseKind.Smooth),HGuard(1.0f)},
    Cues=new[]{C(.35f,Cue.Whoosh)}});

   // ---- Lunge: sinks low with the point on line, then drives in from out of reach. Long recovery.
   Add(new MoveDef{Kind=MoveKind.Lunge,Attack=true,Length=1.20f,LiveFrom=.44f,LiveTo=.64f,LockAt=.32f,BranchAt=.70f,Damage=3.5f,Hit=HitKind.Pierce,
    Lunge=2.8f,LungeFrom=.40f,LungeTo=.58f,MinRange=2.6f,MaxRange=4.4f,Cooldown=5,
    Sword=new[]{SStart(),
     S(.30f,V(.26f,1.22f,-.22f),V(-.06f,.06f,1f),Stop|Aim,EaseKind.Smooth),
     S(.40f,V(.27f,1.22f,-.25f),V(-.06f,.06f,1f),Stop|Aim,EaseKind.Linear),
     S(.52f,V(.08f,1.36f,.60f),V(-.03f,.02f,1f),Stop|Aim,EaseKind.InHard),
     S(.72f,V(.08f,1.36f,.62f),V(-.03f,.02f,1f),Stop|Aim,EaseKind.Linear),
     SGuard(1.20f)},
    Body=new[]{BStart(),B(.30f,36,6,0,4,-.16f,0,0,Stop,EaseKind.Smooth),B(.40f,38,6,0,5,-.18f,0,0,Stop),B(.52f,-24,14,0,16,-.14f,0,0,Stop,EaseKind.InHard),B(.72f,-24,13,0,14,-.13f,0,0,Stop),BGuard(1.20f)},
    Shield=new[]{HStart(),H(.30f,.8f,V(-.14f,1.22f,.34f),V(.15f,0,1f),Stop,EaseKind.Smooth),H(.54f,.8f,V(-.36f,1.14f,.02f),V(-.75f,0,.66f),Stop,EaseKind.OutHard),HGuard(1.20f)},
    Cues=new[]{C(.06f,Cue.Charge),C(.42f,Cue.HeavyWhoosh)}});

   // ---- Rush: crouches behind the shield and charges in a straight line (server moves him). Side-step it or meet it with a shield.
   Add(new MoveDef{Kind=MoveKind.Rush,Attack=true,Length=1.35f,LiveFrom=.46f,LiveTo=.92f,LockAt=.34f,BranchAt=.96f,ArmorFrom=.34f,ArmorTo=.92f,Damage=2.5f,Hit=HitKind.Blunt,ShieldLive=true,
    Lunge=0,MinRange=2.8f,MaxRange=5.5f,Cooldown=9,
    Sword=new[]{SStart(),S(.34f,V(.34f,1.30f,-.16f),V(.25f,.25f,-.93f),Stop,EaseKind.Smooth),S(.96f,V(.34f,1.30f,-.14f),V(.25f,.25f,-.93f),Stop),SGuard(1.35f)},
    Body=new[]{BStart(),B(.34f,-12,16,0,10,-.20f,0,6,Stop,EaseKind.Smooth),B(.46f,22,18,0,20,-.16f,0,4,Stop,EaseKind.InHard),B(.96f,22,16,0,16,-.14f,0,2,Stop),BGuard(1.35f)},
    Shield=new[]{HStart(),H(.34f,1,V(-.06f,1.22f,.30f),V(.15f,.05f,1f),Stop,EaseKind.Smooth),H(.46f,1,V(0f,1.28f,.62f),V(0,.05f,1f),Stop,EaseKind.InHard),H(.96f,1,V(0f,1.28f,.60f),V(0,.05f,1f),Stop),HGuard(1.35f)},
    Cues=new[]{C(.05f,Cue.Charge),C(.40f,Cue.HeavyWhoosh),C(.44f,Cue.Grunt)}});

   // ---- Parry: blade meets the incoming weapon (the client aims the meet key), then beats it aside.
   Add(new MoveDef{Kind=MoveKind.Parry,Length=.75f,LiveFrom=.05f,LiveTo=.30f,BranchAt=.30f,
    Sword=new[]{SStart(),
     S(.10f,V(.10f,1.45f,.42f),V(-.60f,.75f,.30f),Stop|KeyFlag.ParryMeet,EaseKind.OutHard),
     S(.24f,V(.32f,1.40f,.36f),V(.55f,.75f,.20f),Stop,EaseKind.Smooth),
     SGuard(.75f)},
    Body=new[]{BStart(),B(.10f,-12,4,0,2,-.03f,0,0,Stop,EaseKind.OutHard),B(.24f,14,0,0,0,-.02f,0,0,Stop),BGuard(.75f)},
    Cues=new[]{C(.02f,Cue.Whoosh)}});

   // ---- Recoil: his blade bounced off a shield or a sword.
   Add(new MoveDef{Kind=MoveKind.Recoil,Length=.60f,
    Sword=new[]{SStart(),SRel(.13f,V(.12f,.10f,-.28f),V(-30,25,0)),SGuard(.60f)},
    Body=new[]{BStart(),B(.13f,10,-8,0,-8,0f,0,-4,Stop,EaseKind.Out),BGuard(.60f)},
    Shield=new[]{HStart(),HGuard(.40f)}});

   // ---- Flinch: short hit reaction (the springs do most of it).
   Add(new MoveDef{Kind=MoveKind.Flinch,Length=.40f,
    Sword=new[]{SStart(),SRel(.08f,V(.04f,-.06f,-.10f),V(10,10,0)),SGuard(.40f)},
    Body=new[]{BStart(),B(.08f,6,-6,0,-6,0f,0,-6,Stop,EaseKind.Out),BGuard(.40f)}});

   // ---- Stagger: poise broken, arms flung open, wide open to punishment.
   Add(new MoveDef{Kind=MoveKind.Stagger,Length=1.20f,
    Sword=new[]{SStart(),S(.15f,V(.55f,1.05f,.05f),V(.75f,-.30f,.60f),Stop,EaseKind.OutHard),S(.80f,V(.50f,1.08f,.10f),V(.70f,-.40f,.60f),Stop,EaseKind.Smooth),SGuard(1.20f)},
    Body=new[]{BStart(),B(.15f,6,-14,4,-12,-.06f,0,-14,Stop,EaseKind.OutHard),B(.80f,4,-6,2,-5,-.04f,0,-4,Stop,EaseKind.Smooth),BGuard(1.20f)},
    Shield=new[]{HStart(),H(.15f,1,V(-.55f,1.05f,.05f),V(-.8f,.2f,.5f),Stop,EaseKind.OutHard),H(.80f,1,V(-.50f,1.08f,.12f),V(-.7f,.1f,.6f),Stop,EaseKind.Smooth),HGuard(1.20f)},
    Cues=new[]{C(.02f,Cue.Grunt)}});

   // ---- GuardBreak: shield knocked high and wide by too many blocked blows.
   Add(new MoveDef{Kind=MoveKind.GuardBreak,Length=1.35f,
    Sword=new[]{SStart(),S(.18f,V(.42f,1.20f,.00f),V(.60f,-.20f,.75f),Stop,EaseKind.OutHard),S(.95f,V(.40f,1.20f,.05f),V(.60f,-.25f,.75f),Stop),SGuard(1.35f)},
    Body=new[]{BStart(),B(.18f,-25,-10,8,-10,-.04f,0,-10,Stop,EaseKind.OutHard),B(.95f,-15,-4,4,-4,-.03f,0,-3,Stop,EaseKind.Smooth),BGuard(1.35f)},
    Shield=new[]{HStart(),H(.18f,1,V(-.50f,1.55f,.10f),V(-.6f,.6f,.5f),Stop,EaseKind.OutHard),H(.95f,1,V(-.46f,1.40f,.14f),V(-.6f,.4f,.6f),Stop,EaseKind.Smooth),HGuard(1.35f)},
    Cues=new[]{C(.02f,Cue.Grunt)}});

   // ---- Backstep / Sidestep: quick evasions (server moves him; this is the lean).
   Add(new MoveDef{Kind=MoveKind.Backstep,Length=.60f,
    Sword=new[]{SStart(),SGuard(.60f)},
    Body=new[]{BStart(),B(.12f,0,-8,0,-14,.05f,0,0,Stop,EaseKind.OutHard),B(.35f,0,-2,0,-4,0f,0,0,Stop),BGuard(.60f)},
    Cues=new[]{C(.01f,Cue.Dematerialize)}});
   Add(new MoveDef{Kind=MoveKind.Sidestep,Length=.60f,
    Sword=new[]{SStart(),SGuard(.60f)},
    Body=new[]{BStart(),B(.12f,8,0,12,0,.03f,0,0,Stop,EaseKind.OutHard),B(.35f,4,0,4,0,0f,0,0,Stop),BGuard(.60f)},
    Cues=new[]{C(.01f,Cue.Dematerialize)}});

   // ---- Death: knocked back, slumps, lets go of the sword, sinks away.
   Add(new MoveDef{Kind=MoveKind.Death,Length=3.0f,
    Sword=new[]{SStart(),S(.25f,V(.45f,1.20f,.10f),V(.60f,.10f,.80f),Stop,EaseKind.OutHard),S(.75f,V(.30f,.95f,.30f),V(.40f,-.90f,.20f),Stop,EaseKind.Smooth),S(3.0f,V(.30f,.90f,.30f),V(.40f,-.90f,.20f),Stop)},
    Body=new[]{BStart(),B(.25f,8,-18,4,-15,0f,0,-18,Stop,EaseKind.OutHard),B(.75f,4,35,-6,20,-.25f,0,35,Stop,EaseKind.Smooth),B(3.0f,4,40,-8,22,-1.30f,0,40,Stop,EaseKind.In)},
    Shield=new[]{HStart(),H(.25f,1,V(-.50f,1.10f,.15f),V(-.7f,.1f,.7f),Stop,EaseKind.OutHard),H(.75f,1,V(-.36f,.86f,.15f),V(-.5f,-.6f,.6f),Stop,EaseKind.Smooth),H(3.0f,1,V(-.36f,.82f,.15f),V(-.5f,-.6f,.6f),Stop)},
    Cues=new[]{C(.02f,Cue.Grunt),C(.95f,Cue.DropSword)}});

   // ---- Rise: comes up out of the ground at his post.
   Add(new MoveDef{Kind=MoveKind.Rise,Length=2.2f,
    Sword=new[]{new SwordKey{T=0,Grip=V(.15f,.95f,.30f),Dir=V(.10f,-.95f,.20f).normalized,Flags=Stop},S(1.6f,V(.15f,.97f,.30f),V(.10f,-.95f,.20f),Stop),SGuard(2.2f,EaseKind.Snap)},
    Body=new[]{B(0,0,25,0,8,-1.5f,0,30,Stop),B(1.6f,0,10,0,2,0f,0,20,Stop,EaseKind.Out),BGuard(2.2f)},
    Shield=new[]{H(0,1,V(-.34f,.90f,.10f),V(-.9f,0,.3f),Stop),H(1.6f,1,V(-.34f,.95f,.10f),V(-.9f,0,.3f),Stop),HGuard(2.2f)},
    Cues=new[]{C(0f,Cue.Materialize),C(1.65f,Cue.Alert)}});

   // ---- Awaken: pulls his sword from the ground, salutes, takes guard.
   Add(new MoveDef{Kind=MoveKind.Awaken,Length=1.80f,
    Sword=new[]{SStart(),
     S(.50f,V(.05f,1.10f,.38f),V(0f,-1f,.05f),Stop,EaseKind.Smooth),
     S(.92f,V(.10f,1.44f,.26f),V(.02f,1f,.08f),Stop,EaseKind.Smooth),
     S(1.40f,V(.10f,1.45f,.27f),V(.02f,1f,.08f),Stop),
     SGuard(1.80f,EaseKind.Snap)},
    Body=new[]{BStart(),B(.50f,0,8,0,2,0f,0,8,Stop,EaseKind.Smooth),B(.92f,0,-4,0,-2,.02f,0,-2,Stop,EaseKind.Smooth),B(1.40f,0,-4,0,-2,.02f,0,-2,Stop),BGuard(1.80f)},
    Shield=new[]{HStart(),H(.92f,1,V(-.30f,1.05f,.12f),V(-.8f,0,.6f),Stop,EaseKind.Smooth),HGuard(1.80f)},
    Cues=new[]{C(.45f,Cue.Dust),C(.90f,Cue.Alert)}});

   // ---- Taunt: a slow flourish after he wins, then points the blade at you.
   Add(new MoveDef{Kind=MoveKind.Taunt,Length=2.0f,
    Sword=new[]{SStart(),
     S(.35f,V(.30f,1.30f,.32f),V(1f,0f,.25f),Stop,EaseKind.Smooth),
     S(.55f,V(.30f,1.30f,.32f),V(0f,-1f,.25f)),
     S(.75f,V(.30f,1.30f,.32f),V(-1f,0f,.25f)),
     S(.95f,V(.30f,1.30f,.32f),V(0f,1f,.25f)),
     S(1.15f,V(.30f,1.30f,.32f),V(1f,0f,.25f),Stop,EaseKind.Linear),
     S(1.55f,V(.20f,1.40f,.45f),V(-.10f,.05f,1f),Stop|Aim,EaseKind.Smooth),
     SGuard(2.0f)},
    Body=new[]{BStart(),B(.35f,10,0,0,0,0f,0,-4,Stop,EaseKind.Smooth),B(1.55f,-10,4,0,4,0f,0,-6,Stop,EaseKind.Smooth),BGuard(2.0f)}});
  }

  // ------------------------------------------------------------ sampling
  [ThreadStatic] static Vector3[] gp,gd;[ThreadStatic] static float[] gt;[ThreadStatic] static bool[] gs;

  // Sword pose at move time t. start = pose when the move began, guard = the live guard pose.
  internal static SwordPose SampleSword(MoveDef d,float t,SwordPose start,SwordPose guard,float aim,SwordPose parryMeet,bool hasParryMeet){
   var keys=d.Sword;int n=keys.Length;if(n==0)return guard;
   if(gp==null||gp.Length<24){gp=new Vector3[24];gd=new Vector3[24];gt=new float[24];gs=new bool[24];}
   if(n>24)n=24;
   for(int i=0;i<n;i++){
    var k=keys[i];gt[i]=k.T;gs[i]=(k.Flags&KeyFlag.Stop)!=0||i==0||i==n-1;
    if((k.Flags&KeyFlag.Start)!=0){gp[i]=start.Grip;gd[i]=start.Dir;}
    else if((k.Flags&KeyFlag.Guard)!=0){gp[i]=guard.Grip;gd[i]=guard.Dir;}
    else if((k.Flags&KeyFlag.Rel)!=0){gp[i]=start.Grip+k.Grip;gd[i]=Quaternion.Euler(k.Dir)*start.Dir;}
    else if((k.Flags&KeyFlag.ParryMeet)!=0&&hasParryMeet){gp[i]=parryMeet.Grip;gd[i]=parryMeet.Dir;}
    else{gp[i]=k.Grip;gd[i]=k.Dir;if((k.Flags&KeyFlag.Aim)!=0)gp[i].y+=aim;}
   }
   int j;float u;Segment(gt,n,t,out j,out u);
   if(j<0)return new SwordPose{Grip=gp[0],Dir=gd[0]};
   if(j>=n-1)return new SwordPose{Grip=gp[n-1],Dir=gd[n-1]};
   var e=keys[j+1].Ease;
   Vector3 grip,dir;
   if(gs[j]&&gs[j+1]){float w=ShadeMath.Ease(e==EaseKind.Linear?EaseKind.Smooth:e,u);grip=Vector3.LerpUnclamped(gp[j],gp[j+1],w);dir=Slerp(gd[j],gd[j+1],w);}
   else{grip=Hermite(gp,gt,gs,n,j,u);dir=ShadeMath.SafeNormal(Hermite(gd,gt,gs,n,j,u),Slerp(gd[j],gd[j+1],u));}
   return new SwordPose{Grip=grip,Dir=dir};
  }

  [ThreadStatic] static Vector3[] ba,bb,bc;[ThreadStatic] static float[] bt;[ThreadStatic] static bool[] bs;
  internal static BodyPose SampleBody(MoveDef d,float t,BodyPose start,BodyPose guard){
   var keys=d.Body;int n=keys.Length;if(n==0)return guard;
   if(ba==null){ba=new Vector3[24];bb=new Vector3[24];bc=new Vector3[24];bt=new float[24];bs=new bool[24];}
   if(n>24)n=24;
   for(int i=0;i<n;i++){
    var p=Resolve(keys[i],start,guard);
    ba[i]=new Vector3(p.Twist,p.Bend,p.Tilt);bb[i]=new Vector3(p.Lean,p.Dip,p.Spin);bc[i]=new Vector3(p.Head,0,0);
    bt[i]=keys[i].T;bs[i]=(keys[i].Flags&KeyFlag.Stop)!=0||i==0||i==n-1;
   }
   int j;float u;Segment(bt,n,t,out j,out u);
   int at=j<0?0:j>=n-1?n-1:-1;
   Vector3 a,b,c;
   if(at>=0){a=ba[at];b=bb[at];c=bc[at];}
   else if(bs[j]&&bs[j+1]){
    var e=keys[j+1].Ease;float w=ShadeMath.Ease(e==EaseKind.Linear?EaseKind.Smooth:e,u);
    a=Vector3.LerpUnclamped(ba[j],ba[j+1],w);b=Vector3.LerpUnclamped(bb[j],bb[j+1],w);c=Vector3.LerpUnclamped(bc[j],bc[j+1],w);
   }else{a=Hermite(ba,bt,bs,n,j,u);b=Hermite(bb,bt,bs,n,j,u);c=Hermite(bc,bt,bs,n,j,u);}
   return new BodyPose{Twist=a.x,Bend=a.y,Tilt=a.z,Lean=b.x,Dip=b.y,Spin=b.z,Head=c.x};
  }
  static BodyPose Resolve(BodyKey k,BodyPose start,BodyPose guard){
   if((k.Flags&KeyFlag.Start)!=0)return start;
   if((k.Flags&KeyFlag.Guard)!=0){var g=guard;g.Spin+=k.Spin;return g;}
   return new BodyPose{Twist=k.Twist,Bend=k.Bend,Tilt=k.Tilt,Lean=k.Lean,Dip=k.Dip,Spin=k.Spin,Head=k.Head};
  }

  internal static ShieldPose SampleShield(MoveDef d,float t,ShieldPose start,ShieldPose guard){
   var keys=d.Shield;int n=keys.Length;if(n==0)return guard;
   int j;float u;Segment(keys,n,t,out j,out u);
   if(j<0)return ResolveShield(keys[0],start,guard);
   if(j>=n-1)return ResolveShield(keys[n-1],start,guard);
   var a=ResolveShield(keys[j],start,guard);var b=ResolveShield(keys[j+1],start,guard);
   float w=ShadeMath.Ease(keys[j+1].Ease==EaseKind.Linear?EaseKind.Smooth:keys[j+1].Ease,u);
   return new ShieldPose{W=Mathf.Lerp(a.W,b.W,w),Center=Vector3.LerpUnclamped(a.Center,b.Center,w),Normal=Slerp(a.Normal,b.Normal,w)};
  }
  static ShieldPose ResolveShield(ShieldKey k,ShieldPose start,ShieldPose guard){
   if((k.Flags&KeyFlag.Start)!=0)return start;
   if((k.Flags&KeyFlag.Guard)!=0)return guard;
   return new ShieldPose{W=k.W,Center=k.Center,Normal=k.Normal};
  }

  static void Segment(float[] times,int n,float t,out int j,out float u){
   if(t<=times[0]){j=-1;u=0;return;}
   for(int i=0;i<n-1;i++)if(t<times[i+1]){float h=times[i+1]-times[i];j=i;u=h>1e-5f?(t-times[i])/h:1;return;}
   j=n-1;u=1;
  }
  static void Segment(ShieldKey[] keys,int n,float t,out int j,out float u){
   if(t<=keys[0].T){j=-1;u=0;return;}
   for(int i=0;i<n-1;i++)if(t<keys[i+1].T){float h=keys[i+1].T-keys[i].T;j=i;u=h>1e-5f?(t-keys[i].T)/h:1;return;}
   j=n-1;u=1;
  }

  // Time-aware cubic Hermite through the keys (C1 in time); stop keys have zero velocity.
  static Vector3 Hermite(Vector3[] p,float[] t,bool[] stop,int n,int j,float u){
   float h=t[j+1]-t[j];
   Vector3 m0=Tangent(p,t,stop,n,j),m1=Tangent(p,t,stop,n,j+1);
   float u2=u*u,u3=u2*u;
   return (2*u3-3*u2+1)*p[j]+(u3-2*u2+u)*h*m0+(-2*u3+3*u2)*p[j+1]+(u3-u2)*h*m1;
  }
  static Vector3 Tangent(Vector3[] p,float[] t,bool[] stop,int n,int i){
   if(stop[i]||i<=0||i>=n-1)return Vector3.zero;
   float dt=t[i+1]-t[i-1];return dt>1e-5f?(p[i+1]-p[i-1])/dt:Vector3.zero;
  }
  internal static Vector3 Slerp(Vector3 a,Vector3 b,float t){
   if(a.sqrMagnitude<1e-6f)return b;if(b.sqrMagnitude<1e-6f)return a;
   return Vector3.SlerpUnclamped(a.normalized,b.normalized,t);
  }

  // Root motion forward at move time t, as a fraction of Lunge (smooth in [LungeFrom, LungeTo]).
  internal static float LungeFraction(MoveDef d,float t){return d.Lunge<=0?0:ShadeMath.Smooth(ShadeMath.Remap(d.LungeFrom,d.LungeTo,t));}
 }
}
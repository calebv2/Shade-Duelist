using System;
using System.Globalization;
using UnityEngine;

namespace ShadeDuelistMod {
 internal enum ShadeMode : byte {Dormant=0,Alert=1,Duel=2,Return=3,Dead=4,Rising=5}
 internal enum YawMode : byte {FaceTarget=0,Fixed=1,FaceMotion=2}
 internal enum MotionEase : byte {Linear=0,Smooth=1,Dash=2,Leap=3}
 internal enum ShadeEvent : byte {None=0,Hurt=1,Blocked=2,Clash=3,Parried=4,ShieldStruck=5,Struck=6,Kill=7,GuardBreak=8,Stagger=9,Slam=10,Burst=11}
 [Flags] internal enum ShadeFlags : byte {None=0,Mirror=1,Rage=2,GuardDown=4,Pressing=8}

 // Everything a modded client needs to draw one Shade, sent on every change
 // and twice a second. Motion is a straight segment (From -> To) that starts
 // after Delay and takes Duration; times are "already played" at send time.
 internal sealed class ShadeState {
  internal uint Id,Seq;internal int Post;internal ShadeMode Mode;internal byte Hp;internal int Target;internal ShadeFlags Flags;
  internal Vector3 From,To;internal float MotionElapsed,MotionDelay,MotionDuration;internal MotionEase Ease;internal float Apex;
  internal YawMode YawMode;internal float Yaw;
  internal uint ActionSeq;internal MoveKind Action;internal sbyte Variant;internal float ActionElapsed,ActionSpeed=1;
  internal uint EventSeq;internal ShadeEvent Event;internal Vector3 EventAt;internal int EventBy;
  internal byte Guard;internal byte Difficulty=3;internal uint Gear;

  internal ShadeState Clone(){return (ShadeState)MemberwiseClone();}
 }

 internal static class ShadeProtocol {
  internal const uint ClonePrefabHash=57494u;   // native PlayerLikeSpectralGhost (same body as RepairShop / Traveling Vendor)
  internal const string Command="shadeduelist";
  internal const string ReadyPrefix="SHADE_READY_V1|";
  internal const string StatePrefix="SHADE_STATE_V1|";
  internal const string GonePrefix="SHADE_GONE_V1|";
  internal const string GearPrefix="SHADE_GEAR_V1|";
  static readonly CultureInfo Inv=CultureInfo.InvariantCulture;

  internal static string PingCommand(string nonce){return Command+" ping "+nonce;}
  internal static bool TryPing(string[] words,out string nonce){
   nonce=null;
   if(words.Length!=3||!string.Equals(words[1],"ping",StringComparison.OrdinalIgnoreCase))return false;
   Guid parsed;if(words[2].Length!=32||!Guid.TryParseExact(words[2],"N",out parsed))return false;
   nonce=words[2];return true;
  }
  // shadeduelist g <shade id>: send me what this Shade holds.
  internal static string GearRequest(uint id){return Command+" g "+id.ToString(Inv);}
  internal static bool TryGearRequest(string[] words,out uint id){id=0;return words.Length==3&&words[1]=="g"&&uint.TryParse(words[2],NumberStyles.None,Inv,out id)&&id!=0;}
  internal static string EncodeGear(uint id,uint hash,string sword,string shield,string armor){return id.ToString(Inv)+"|"+hash.ToString(Inv)+"|"+(sword??GearSpec.None)+"|"+(shield??GearSpec.None)+"|"+(ShadeArmorLink.PlainLook(armor)?armor??"":"");}
  // The armor look (fifth field) is Player Armor's own text; older senders leave it out.
  internal static bool TryParseGear(string payload,out uint id,out uint hash,out GearSpec sword,out GearSpec shield,out string armor){
   id=hash=0;sword=shield=null;armor="";if(string.IsNullOrEmpty(payload)||payload.Length>4300)return false;
   var p=payload.Split('|');if(p.Length!=4&&p.Length!=5)return false;
   if(p.Length==5){if(!ShadeArmorLink.PlainLook(p[4]))return false;armor=p[4];}
   return uint.TryParse(p[0],NumberStyles.None,Inv,out id)&&uint.TryParse(p[1],NumberStyles.None,Inv,out hash)&&GearSpec.TryParse(p[2],out sword)&&GearSpec.TryParse(p[3],out shield);
  }
  internal static string[] Words(string command){
   if(string.IsNullOrEmpty(command)||command.Length>200)return null;
   var words=command.Trim().Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
   if(words.Length<2||!string.Equals(words[0],Command,StringComparison.OrdinalIgnoreCase))return null;
   return words;
  }

  // ---------------------------------------------------------------- reports (client -> server)
  // shadeduelist r <shade id> <action seq> <kind> <x> <y> <z> <value>
  internal enum ReportKind : byte {HitMe=0,ShieldBlocked=1,WeaponParried=2,StruckShield=3,StruckSword=4,Shockwave=5}
  internal struct Report {internal uint Id,ActionSeq;internal ReportKind Kind;internal Vector3 At;internal float Value;}
  static readonly string[] ReportCodes={"h","b","p","g","s","w"};
  internal static string ReportCommand(Report r){
   return Command+" r "+r.Id.ToString(Inv)+" "+r.ActionSeq.ToString(Inv)+" "+ReportCodes[(int)r.Kind]+" "+F2(r.At.x)+" "+F2(r.At.y)+" "+F2(r.At.z)+" "+F2(r.Value);
  }
  internal static bool TryReport(string[] w,out Report r){
   r=new Report();
   if(w.Length!=9||w[1]!="r")return false;
   if(!uint.TryParse(w[2],NumberStyles.None,Inv,out r.Id)||!uint.TryParse(w[3],NumberStyles.None,Inv,out r.ActionSeq))return false;
   int kind=Array.IndexOf(ReportCodes,w[4]);if(kind<0)return false;r.Kind=(ReportKind)kind;
   float x,y,z,v;
   if(!Num(w[5],out x)||!Num(w[6],out y)||!Num(w[7],out z)||!Num(w[8],out v))return false;
   r.At=new Vector3(x,y,z);r.Value=v;return true;
  }
  static bool Num(string s,out float v){return float.TryParse(s,NumberStyles.Float,Inv,out v)&&!float.IsNaN(v)&&!float.IsInfinity(v)&&Mathf.Abs(v)<1e6f;}
  static string F2(float v){return v.ToString("0.###",Inv);}
  static string F(float v){return v.ToString("0.####",Inv);}

  // ---------------------------------------------------------------- state (server -> client)
  const int Fields=34;
  internal static string Encode(ShadeState s){
   var p=new string[Fields];
   p[0]=s.Id.ToString(Inv);p[1]=s.Seq.ToString(Inv);p[2]=s.Post.ToString(Inv);p[3]=((int)s.Mode).ToString(Inv);p[4]=s.Hp.ToString(Inv);
   p[5]=s.Target.ToString(Inv);p[6]=((int)s.Flags).ToString(Inv);
   p[7]=F(s.From.x);p[8]=F(s.From.y);p[9]=F(s.From.z);p[10]=F(s.To.x);p[11]=F(s.To.y);p[12]=F(s.To.z);
   p[13]=F(s.MotionElapsed);p[14]=F(s.MotionDelay);p[15]=F(s.MotionDuration);p[16]=((int)s.Ease).ToString(Inv);p[17]=F(s.Apex);
   p[18]=((int)s.YawMode).ToString(Inv);p[19]=F(s.Yaw);
   p[20]=s.ActionSeq.ToString(Inv);p[21]=((int)s.Action).ToString(Inv);p[22]=((int)s.Variant).ToString(Inv);p[23]=F(s.ActionElapsed);p[24]=F(s.ActionSpeed);
   p[25]=s.EventSeq.ToString(Inv);p[26]=((int)s.Event).ToString(Inv);p[27]=F(s.EventAt.x);p[28]=F(s.EventAt.y);p[29]=F(s.EventAt.z);p[30]=s.EventBy.ToString(Inv);
   p[31]=s.Guard.ToString(Inv);p[32]=s.Difficulty.ToString(Inv);p[33]=s.Gear.ToString(Inv);
   return string.Join("|",p);
  }
  internal static bool TryParse(string payload,out ShadeState s){
   s=null;if(string.IsNullOrEmpty(payload)||payload.Length>1000)return false;
   var p=payload.Split('|');if(p.Length!=Fields)return false;
   uint id,seq,aseq,eseq,gear;int post,mode,hp,target,flags,ease,yawMode,action,variant,ev,by,guard,diff;
   if(!uint.TryParse(p[0],NumberStyles.None,Inv,out id)||id==0||!uint.TryParse(p[1],NumberStyles.None,Inv,out seq))return false;
   if(!int.TryParse(p[2],NumberStyles.Integer,Inv,out post)||!int.TryParse(p[3],NumberStyles.None,Inv,out mode)||mode>5)return false;
   if(!int.TryParse(p[4],NumberStyles.None,Inv,out hp)||hp>100||!int.TryParse(p[5],NumberStyles.Integer,Inv,out target)||!int.TryParse(p[6],NumberStyles.None,Inv,out flags)||flags>255)return false;
   var f=new float[13];int[] at={7,8,9,10,11,12,13,14,15,17,19,23,24};
   for(int i=0;i<at.Length;i++)if(!Num(p[at[i]],out f[i]))return false;
   if(!int.TryParse(p[16],NumberStyles.None,Inv,out ease)||ease>3||!int.TryParse(p[18],NumberStyles.None,Inv,out yawMode)||yawMode>2)return false;
   if(!uint.TryParse(p[20],NumberStyles.None,Inv,out aseq)||!int.TryParse(p[21],NumberStyles.None,Inv,out action)||ShadeMoves.Get((MoveKind)action)==null&&action!=0)return false;
   if(!int.TryParse(p[22],NumberStyles.Integer,Inv,out variant)||variant<-128||variant>127)return false;
   if(!uint.TryParse(p[25],NumberStyles.None,Inv,out eseq)||!int.TryParse(p[26],NumberStyles.None,Inv,out ev)||ev>10)return false;
   float ex,ey,ez;if(!Num(p[27],out ex)||!Num(p[28],out ey)||!Num(p[29],out ez))return false;
   if(!int.TryParse(p[30],NumberStyles.Integer,Inv,out by)||!int.TryParse(p[31],NumberStyles.None,Inv,out guard)||guard>100||!int.TryParse(p[32],NumberStyles.None,Inv,out diff)||diff<1||diff>5)return false;
   if(!uint.TryParse(p[33],NumberStyles.None,Inv,out gear))return false;
   if(f[6]<0||f[7]<0||f[8]<0||f[8]>60||f[11]<0||f[11]>60||f[12]<=0||f[12]>4)return false;
   s=new ShadeState{Id=id,Seq=seq,Post=post,Mode=(ShadeMode)mode,Hp=(byte)hp,Target=target,Flags=(ShadeFlags)flags,
    From=new Vector3(f[0],f[1],f[2]),To=new Vector3(f[3],f[4],f[5]),MotionElapsed=f[6],MotionDelay=f[7],MotionDuration=f[8],Ease=(MotionEase)ease,Apex=f[9],
    YawMode=(YawMode)yawMode,Yaw=f[10],ActionSeq=aseq,Action=(MoveKind)action,Variant=(sbyte)variant,ActionElapsed=f[11],ActionSpeed=f[12],
    EventSeq=eseq,Event=(ShadeEvent)ev,EventAt=new Vector3(ex,ey,ez),EventBy=by,Guard=(byte)guard,Difficulty=(byte)diff,Gear=gear};
   return true;
  }

  // ---------------------------------------------------------------- motion sampling (server and client agree)
  internal static float MotionProgress(MotionEase ease,float u){
   u=Mathf.Clamp01(u);
   switch(ease){
    case MotionEase.Smooth:return u*u*(3-2*u);
    case MotionEase.Dash:{float v=1-u;return 1-v*v*v;}     // bursts off, brakes into the end
    case MotionEase.Leap:return u;                          // constant ground speed, height from Apex
    default:return u;
   }
  }
  // Position along the segment at elapsed time (ground height not included except the leap arc).
  internal static Vector3 SampleMotion(Vector3 from,Vector3 to,float elapsed,float delay,float duration,MotionEase ease,float apex){
   float t=elapsed-delay;
   if(duration<=0||t>=duration)return to;if(t<=0)return from;
   float u=t/duration;var p=Vector3.LerpUnclamped(from,to,MotionProgress(ease,u));
   if(ease==MotionEase.Leap)p.y+=apex*4*u*(1-u);
   return p;
  }
  internal static Vector3 SampleMotion(ShadeState s,float elapsed){return SampleMotion(s.From,s.To,elapsed,s.MotionDelay,s.MotionDuration,s.Ease,s.Apex);}
  internal static bool InLeap(ShadeState s,float elapsed){float t=elapsed-s.MotionDelay;return s.Ease==MotionEase.Leap&&t>0&&t<s.MotionDuration;}
 }
}

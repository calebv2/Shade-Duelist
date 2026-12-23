using System;
using System.Collections.Generic;
using Alta.Impact;
using UnityEngine;

namespace ShadeDuelistMod {
 // What a Shade can see of one player on the server: body, head, the weapon
 // they hold (its tip and how fast it moves) and whether a shield is up.
 internal sealed class ShadeSeen {
  internal Player Player;internal PlayerController C;internal int Id;internal string Name;
  internal Vector3 Feet,Head,Chest,Velocity;
  internal bool Alive,Armed,HasShield;
  internal Vector3 Hand,HandVelocity,Tip,TipVelocity,ShieldCenter;internal float TipSpeed;
  // How far the weapon tip has been reaching out from the body lately (flat metres, held for a few seconds).
  internal float Reach;
  internal float LastSwingAt=-99f,LastSeen;internal Vector3 LastSwingVelocity;
  Vector3 lastFeet,lastTip,lastHand;float lastAt;bool primed;
  Pickup cachedWeapon;Vector3 tipLocal;

  // What a held item is, worked out once per item (reading names and components allocates).
  static readonly Dictionary<Pickup,byte> kinds=new Dictionary<Pickup,byte>();
  static byte Kind(Pickup p){
   byte k;if(kinds.TryGetValue(p,out k))return k;if(kinds.Count>512)kinds.Clear();
   var n=p.name;bool shield=n.IndexOf("shield",StringComparison.OrdinalIgnoreCase)>=0||n.IndexOf("buckler",StringComparison.OrdinalIgnoreCase)>=0;
   k=shield?(byte)1:p.GetComponent<ImpactTool>()!=null?(byte)2:(byte)0;kinds[p]=k;return k;
  }
  internal static bool IsShield(Pickup p){return p!=null&&Kind(p)==1;}
  internal static bool IsWeapon(Pickup p){return p!=null&&Kind(p)==2;}

  internal bool Update(float now){
   if(C==null)return false;
   Alive=C.IsAlive&&C.Health!=null&&C.Health.Health>0;Feet=C.PlayerFeetPosition;Head=C.Head!=null?C.Head.position:Feet+Vector3.up*1.6f;Chest=Vector3.Lerp(Feet,Head,.72f);
   Pickup weapon=null,shield=null;Controller weaponHand=null;
   Held(C.RightController,ref weapon,ref shield,ref weaponHand);Held(C.LeftController,ref weapon,ref shield,ref weaponHand);
   Armed=weapon!=null;HasShield=shield!=null;
   Hand=weaponHand!=null?weaponHand.transform.position:C.RightController!=null?C.RightController.transform.position:Chest;
   if(weapon!=null){if(weapon!=cachedWeapon)CacheTip(weapon);Tip=weapon.transform.TransformPoint(tipLocal);}else{cachedWeapon=null;Tip=Hand;}
   ShieldCenter=shield!=null?shield.transform.position:Chest;
   float dt=primed?now-lastAt:0;
   if(dt>1e-3f&&dt<.5f){
    float k=Mathf.Clamp01(dt*18f);
    Velocity=Vector3.Lerp(Velocity,(Feet-lastFeet)/dt,Mathf.Clamp01(dt*8f));
    HandVelocity=Vector3.Lerp(HandVelocity,(Hand-lastHand)/dt,k);
    TipVelocity=Vector3.Lerp(TipVelocity,(Tip-lastTip)/dt,k);
   }else if(!primed||dt>=.5f){Velocity=HandVelocity=TipVelocity=Vector3.zero;}
   if(dt>1e-3f&&dt<.5f){var off=Tip-Feet;off.y=0;Reach=Armed?Mathf.Max(off.magnitude,Reach-dt*.12f):Mathf.Max(0,Reach-dt*.5f);}
   TipSpeed=Armed?TipVelocity.magnitude:HandVelocity.magnitude;
   if(TipSpeed>3.2f){if(now-LastSwingAt>.35f)LastSwingVelocity=TipVelocity;else if(TipSpeed>LastSwingVelocity.magnitude)LastSwingVelocity=TipVelocity;LastSwingAt=now;}
   lastFeet=Feet;lastTip=Tip;lastHand=Hand;lastAt=now;primed=true;LastSeen=now;
   return true;
  }
  static void Held(Controller c,ref Pickup weapon,ref Pickup shield,ref Controller weaponHand){
   if(c==null||c.Interactor==null)return;
   var p=c.Interactor.InteractingWith as Pickup;if(p==null)return;
   if(IsShield(p)){if(shield==null)shield=p;}
   else if(weapon==null&&IsWeapon(p)){weapon=p;weaponHand=c;}
  }
  void CacheTip(Pickup weapon){
   cachedWeapon=weapon;tipLocal=Vector3.zero;
   Bounds b;if(!ShadeShapes.ItemBounds(weapon.transform,weapon.Colliders,out b))return;
   var e=b.extents;int axis=e.x>=e.y&&e.x>=e.z?0:e.y>=e.z?1:2;
   var a=b.center;a[axis]+=e[axis];var z=b.center;z[axis]-=e[axis];
   var hand=weapon.transform.InverseTransformPoint(Hand);
   tipLocal=(a-hand).sqrMagnitude>=(z-hand).sqrMagnitude?a:z;
  }
  // The player's weapon is coming at this point fast.
  internal bool Incoming(Vector3 at,float reach){
   if(!Alive||TipSpeed<2.6f)return false;
   var to=at-Tip;float d=to.magnitude;if(d>reach)return false;
   return Vector3.Dot(TipVelocity,to/Mathf.Max(d,.05f))>1.6f;
  }
  // Shield held between the player's chest and this point.
  internal bool ShieldUpToward(Vector3 at){
   if(!HasShield)return false;var rel=ShieldCenter-Chest;var dir=at-Chest;dir.y=0;if(dir.sqrMagnitude<.01f)return false;
   return rel.magnitude<.75f&&Vector3.Dot(rel,dir.normalized)>.12f;
  }
 }
}

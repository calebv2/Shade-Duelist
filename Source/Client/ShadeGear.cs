using System.Linq;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using Alta.Networking;
using Alta.Utilities.Atlas;
using HarmonyLib;
using UnityEngine;

namespace ShadeDuelistMod {
 // What one of the Shade's hands holds, drawn from the game's own item
 // prefabs (renderers only: no scripts, no network entity, nothing to pick
 // up). The item is placed in the hand's "canonical" frame, the frame his
 // moves are authored in: for a weapon the blade runs along +Y with the true
 // edge toward +X and the palm at (0,-0.2,0); for a shield the face looks
 // along +Y, the handle bar runs along Z and the palm sits at (0,-0.067,0).
 // Any item is fitted into that frame from its own grab point and shape.
 internal sealed class ShadeGearModel {
  internal GameObject Anchor;          // the canonical frame; follows the hand
  internal Transform Item;             // the item's root inside the frame
  internal Bounds Bounds;              // everything drawn, in the canonical frame
  internal float BladeFrom=ShadePoser.BladeBase,BladeTo=ShadePoser.BladeTip;
  internal Vector3 Face=new Vector3(0,.014f,0);internal float Radius=ShadePoser.ShieldRadius;
  internal readonly List<Collider> Colliders=new List<Collider>();
  internal Rigidbody Body;internal bool Shield;
  internal void Destroy(){if(Anchor!=null)UnityEngine.Object.Destroy(Anchor);Anchor=null;}
 }

 internal static class ShadeGearBuilder {
  internal const int GearLayer=23;   // NotInteractingWithPlayerBody: blocks held items, never the player's body
  static readonly Regex Skip=new Regex("LOD[1-9]|damaged|worn|collision|bounds|dock|bubble|highlight|outline|glow|weapon_grab|ghost|preview",RegexOptions.IgnoreCase);
  static readonly Vector3 SwordPalm=new Vector3(0,-.20f,0),ShieldPalm=new Vector3(0,-.067f,0);
  static readonly FieldInfo GrabPosition=AccessTools.Field(typeof(GrabPoint),"position"),GrabEuler=AccessTools.Field(typeof(GrabPoint),"rotationEuler"),GrabLinear=AccessTools.Field(typeof(GrabPoint),"linear");
  static readonly FieldInfo PartRenderers=AccessTools.Field(typeof(PhysicalMaterialPart),"renderers"),PartChannel=AccessTools.Field(typeof(PhysicalMaterialPart),"materialChannel");
  static readonly Dictionary<string,PhysicalMaterial> materialCache=new Dictionary<string,PhysicalMaterial>();

  internal static ShadeGearModel Build(GearSpec spec,bool shieldHand,string name){
   if(spec==null||spec.Empty)return null;
   var anchor=new GameObject(name);anchor.SetActive(false);
   var item=new GameObject("item").transform;item.SetParent(anchor.transform,false);
   var copies=new List<KeyValuePair<Renderer,string>>();NetworkPrefab rootPrefab=null;
   for(int i=0;i<spec.Parts.Count;i++){
    var part=spec.Parts[i];NetworkPrefab prefab=null;try{prefab=PrefabManager.GetPrefab(part.Prefab);}catch{}
    if(prefab==null){Core.Warn("SHADE_GEAR_MISSING prefab "+part.Prefab);continue;}
    if(i==0)rootPrefab=prefab;
    var holder=new GameObject(prefab.name).transform;holder.SetParent(item,false);holder.localPosition=part.Position;holder.localRotation=part.Rotation;
    CopyPart(prefab,holder,part,i==0,copies);
   }
   if(copies.Count==0||rootPrefab==null){UnityEngine.Object.Destroy(anchor);return null;}
   ApplyLook(spec.Tint,copies);
   var model=new ShadeGearModel{Anchor=anchor,Item=item,Shield=shieldHand};
   Fit(model,rootPrefab,shieldHand,copies);
   AddColliders(model);
   foreach(var t in anchor.GetComponentsInChildren<Transform>(true))if(t.GetComponent<Collider>()==null)t.gameObject.layer=0;
   anchor.SetActive(true);
   return model;
  }

  // ---------------------------------------------------------------- copying
  static void CopyPart(NetworkPrefab prefab,Transform holder,GearPart part,bool root,List<KeyValuePair<Renderer,string>> copies){
   var source=prefab.transform;var map=new Dictionary<Renderer,Renderer>();
   foreach(var renderer in source.GetComponentsInChildren<Renderer>(true)){
    if(renderer is ParticleSystemRenderer||renderer is TrailRenderer||renderer is LineRenderer)continue;
    var path=Path(renderer.transform,source);if(!renderer.enabled||Skip.IsMatch(path))continue;
    Mesh mesh=null;var skinned=renderer as SkinnedMeshRenderer;
    if(skinned!=null)mesh=skinned.sharedMesh;else{var f=renderer.GetComponent<MeshFilter>();if(f!=null)mesh=f.sharedMesh;}
    if(mesh==null)continue;
    var go=new GameObject(renderer.name);go.transform.SetParent(holder,false);
    var t=renderer.transform;
    go.transform.localPosition=source.InverseTransformPoint(t.position);
    go.transform.localRotation=Quaternion.Inverse(source.rotation)*t.rotation;
    go.transform.localScale=Divide(t.lossyScale,source.lossyScale);
    go.AddComponent<MeshFilter>().sharedMesh=mesh;
    var copy=go.AddComponent<MeshRenderer>();copy.sharedMaterials=renderer.sharedMaterials;
    copy.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.On;
    map[renderer]=copy;copies.Add(new KeyValuePair<Renderer,string>(copy,path));
   }
   // Metals: per physical material part of the prefab, in order.
   if(part.Materials.Length==0)return;
   var parts=new List<PhysicalMaterialPart>();
   foreach(var p in source.GetComponentsInChildren<PhysicalMaterialPart>(true))if(p!=null)parts.Add(p);
   if(parts.Count==0){
    // A fixed item (like the Katana) has no metal slot: the first metal goes on its blade.
    var m=FindMaterial(part.Materials[0]);if(m==null)return;var mat=SafeMaterial(m,false);if(mat==null)return;
    foreach(var pair in map){var path=Path(pair.Key.transform,source);if(path.IndexOf("blade",StringComparison.OrdinalIgnoreCase)>=0||path.IndexOf("edge",StringComparison.OrdinalIgnoreCase)>=0)Set(pair.Value,mat);}
    return;
   }
   var done=new HashSet<Renderer>();var applied=new List<KeyValuePair<Renderer[],MaterialRect>>();
   for(int k=0;k<parts.Count&&k<part.Materials.Length;k++){
    if(string.IsNullOrEmpty(part.Materials[k]))continue;var m=FindMaterial(part.Materials[k]);if(m==null)continue;
    var channel=PartChannel!=null?(PhysicalMaterialChannel)PartChannel.GetValue(parts[k]):PhysicalMaterialChannel.A;
    var renderers=PartRenderers!=null?PartRenderers.GetValue(parts[k]) as Renderer[]:null;if(renderers==null)continue;
    MaterialRect rect;try{rect=m.GetNonDeformingMaterial(channel);}catch{continue;}
    applied.Add(new KeyValuePair<Renderer[],MaterialRect>(renderers,rect));
    foreach(var r in renderers){Renderer copy;if(r!=null&&map.TryGetValue(r,out copy)){Paint(copy,rect);done.Add(r);}}
   }
   // A forged blade's LOD0 mesh (ForgedModel) is left out of its part's renderer list: give it the
   // metal of the part whose renderers share its parent.
   foreach(var pair in map){
    if(done.Contains(pair.Key))continue;var parent=pair.Key.transform.parent;
    foreach(var a in applied)if(a.Key.Any(r=>r!=null&&r.transform.parent==parent)){Paint(pair.Value,a.Value);break;}
   }
  }
  static void Paint(Renderer copy,MaterialRect rect){
   copy.sharedMaterial=rect.Material;
   if(rect.NeedsFixing){var f=copy.GetComponent<MeshFilter>();if(f!=null)try{f.GetAtlasedMesh(rect);}catch(Exception e){Core.Warn("SHADE_GEAR_ATLAS "+e.Message);}}
  }
  static void Set(Renderer r,Material m){var mats=r.sharedMaterials;for(int i=0;i<mats.Length;i++)mats[i]=m;r.sharedMaterials=mats;}
  static Material SafeMaterial(PhysicalMaterial m,bool atlased){
   try{return atlased?m.GetNonDeformingMaterial(PhysicalMaterialChannel.A).Material:m.GetNonAtlasedNonDeformingMaterial(PhysicalMaterialChannel.A);}catch{return null;}
  }
  internal static PhysicalMaterial FindMaterial(string token){
   if(string.IsNullOrEmpty(token))return null;PhysicalMaterial hit;
   if(materialCache.TryGetValue(token,out hit)&&hit!=null)return hit;
   uint hash;var name=token.Replace('_',' ');
   foreach(var m in Resources.FindObjectsOfTypeAll<PhysicalMaterial>()){
    if(m==null)continue;
    if(uint.TryParse(token,out hash)?m.Hash==hash:m.name.Equals(name,StringComparison.OrdinalIgnoreCase)){materialCache[token]=m;return m;}
   }
   return null;
  }
  static void ApplyLook(string look,List<KeyValuePair<Renderer,string>> copies){
   if(string.IsNullOrEmpty(look))return;
   Material m=null;
   if(look==ShadeLooks.Dark){var dark=FindMaterial(ShadeLook.DarkSteel);if(dark!=null)m=SafeMaterial(dark,false);if(m==null){dark=FindMaterial(ShadeLook.Valyan);if(dark!=null)m=SafeMaterial(dark,false);}}
   else if(look==ShadeLooks.Shadow)m=ShadeLook.GearShadow();
   if(m==null)return;
   foreach(var pair in copies)Set(pair.Key,m);
  }
  static string Path(Transform t,Transform root){var s=t.name;while(t.parent!=null&&t!=root){t=t.parent;if(t==root)break;s=t.name+"/"+s;}return s;}
  static Vector3 Divide(Vector3 a,Vector3 b){return new Vector3(b.x==0?a.x:a.x/b.x,b.y==0?a.y:a.y/b.y,b.z==0?a.z:a.z/b.z);}

  // ---------------------------------------------------------------- fitting
  static void Fit(ShadeGearModel model,NetworkPrefab rootPrefab,bool shieldHand,List<KeyValuePair<Renderer,string>> copies){
   var item=model.Item;
   var local=BoundsIn(item,copies);   // item space
   Vector3 gp;Quaternion gr;Vector3 linear;
   if(!Grab(rootPrefab,shieldHand,out gp,out gr,out linear)){gp=shieldHand?ShieldPalm:SwordPalm;gr=Quaternion.identity;linear=Vector3.zero;}
   var forward=gr*Vector3.forward;   // grab forward runs along the handle toward the business end
   Quaternion frame;Vector3 palm;
   if(!shieldHand){
    var tip=forward;
    // If the grab frame is odd, point the blade at the far end of the item.
    var size=local.size;int longest=size.x>=size.y&&size.x>=size.z?0:size.y>=size.z?1:2;
    var axis=Vector3.zero;axis[longest]=1;
    if(Mathf.Abs(Vector3.Dot(tip,axis))<.7f){float toMax=local.max[longest]-gp[longest],toMin=gp[longest]-local.min[longest];tip=toMax>=toMin?axis:-axis;}
    tip=tip.normalized;
    // Edge: the wider of the two cross axes; on a curved blade the edge is the convex side.
    Vector3 best=Vector3.right;float width=-1;
    for(int i=0;i<3;i++){var a=Vector3.zero;a[i]=1;if(Mathf.Abs(Vector3.Dot(a,tip))>.7f)continue;if(size[i]>width){width=size[i];best=a;}}
    var edge=ShadeMath.Perp(best,tip,Vector3.right);
    float bow=Vector3.Dot(local.center-gp,edge);if(bow>.01f)edge=-edge;
    frame=Quaternion.LookRotation(Vector3.Cross(edge,tip),tip);
    palm=gp+linear*.5f;
    var inv=Quaternion.Inverse(frame);
    item.localRotation=inv;item.localPosition=SwordPalm-inv*palm;
   }else{
    // Face normal: the thinnest axis, pointing away from the hand.
    var size=local.size;int thin=size.x<=size.y&&size.x<=size.z?0:size.y<=size.z?1:2;
    var normal=Vector3.zero;normal[thin]=1;if(Vector3.Dot(local.center-gp,normal)<0)normal=-normal;
    var bar=ShadeMath.Perp(forward,normal,thin==2?Vector3.right:Vector3.forward);
    frame=Quaternion.LookRotation(-bar,normal);
    palm=gp;
    var inv=Quaternion.Inverse(frame);
    item.localRotation=inv;item.localPosition=ShieldPalm-inv*palm;
   }
   var canonical=BoundsIn(model.Anchor.transform,copies);model.Bounds=canonical;
   if(!shieldHand){
    model.BladeTo=Mathf.Max(canonical.max.y,.3f);
    model.BladeFrom=Mathf.Lerp(SwordPalm.y,model.BladeTo,.22f);
   }else{
    model.Face=new Vector3(canonical.center.x,Mathf.Max(canonical.center.y,0),canonical.center.z);
    model.Radius=Mathf.Clamp(Mathf.Max(canonical.extents.x,canonical.extents.z),.12f,.9f);
   }
  }
  static Bounds BoundsIn(Transform space,List<KeyValuePair<Renderer,string>> copies){
   var b=new Bounds();bool any=false;var w2l=space.worldToLocalMatrix;
   foreach(var pair in copies){
    var f=pair.Key.GetComponent<MeshFilter>();if(f==null||f.sharedMesh==null)continue;
    var mb=f.sharedMesh.bounds;var m=w2l*pair.Key.transform.localToWorldMatrix;var h=mb.extents;
    for(int i=0;i<8;i++){
     var c=m.MultiplyPoint3x4(mb.center+new Vector3((i&1)==0?-h.x:h.x,(i&2)==0?-h.y:h.y,(i&4)==0?-h.z:h.z));
     if(!any){b=new Bounds(c,Vector3.zero);any=true;}else b.Encapsulate(c);
    }
   }
   return b;
  }
  // The grab point a right hand (weapon) or left hand (shield) uses, in the prefab's space.
  static bool Grab(NetworkPrefab prefab,bool left,out Vector3 position,out Quaternion rotation,out Vector3 linear){
   position=Vector3.zero;rotation=Quaternion.identity;linear=Vector3.zero;
   var pickup=prefab.GetComponent<Pickup>();if(pickup==null||pickup.GrabPoints==null)return false;
   var root=prefab.transform;
   foreach(var g in pickup.GrabPoints){
    if(g==null||g.IsDisabled)continue;
    var block=g.NonDockedRestriction;
    if(left?(block&PickupFromDockRestriction.NoLeftHand)!=0:(block&PickupFromDockRestriction.NoRightHand)!=0)continue;
    var p=GrabPosition!=null?(Vector3)GrabPosition.GetValue(g):Vector3.zero;
    var e=GrabEuler!=null?(Vector3)GrabEuler.GetValue(g):Vector3.zero;
    linear=GrabLinear!=null?(Vector3)GrabLinear.GetValue(g):Vector3.zero;
    if(g.Transform!=null){
     position=root.InverseTransformPoint(g.Transform.TransformPoint(p));
     rotation=Quaternion.Inverse(root.rotation)*g.Transform.rotation*Quaternion.Euler(e);
    }else{position=p;rotation=Quaternion.Euler(e);}
    return true;
   }
   return false;
  }

  // ---------------------------------------------------------------- blocking
  // Kinematic colliders on a layer that held items hit and player bodies pass through.
  static void AddColliders(ShadeGearModel model){
   var go=model.Anchor;var b=model.Bounds;
   model.Body=go.AddComponent<Rigidbody>();model.Body.isKinematic=true;model.Body.useGravity=false;model.Body.interpolation=RigidbodyInterpolation.None;
   model.Body.collisionDetectionMode=CollisionDetectionMode.ContinuousSpeculative;
   if(!model.Shield){
    var c=new GameObject("blade").AddComponent<BoxCollider>();c.transform.SetParent(go.transform,false);
    c.center=new Vector3(0,(model.BladeFrom+model.BladeTo)*.5f,0);c.size=new Vector3(.06f,model.BladeTo-model.BladeFrom,.03f);
    model.Colliders.Add(c);
   }else{
    float r=model.Radius*.95f,thick=Mathf.Clamp(b.size.y*.5f,.03f,.08f);
    for(int i=0;i<2;i++){
     var c=new GameObject("face"+i).AddComponent<BoxCollider>();c.transform.SetParent(go.transform,false);
     c.transform.localPosition=model.Face;c.transform.localRotation=Quaternion.Euler(0,45*i,0);
     c.size=new Vector3(r*1.7f,thick,r*1.7f);model.Colliders.Add(c);
    }
   }
   foreach(var c in model.Colliders)c.gameObject.layer=GearLayer;
   go.layer=GearLayer;
  }
 }

 // Reports what of the local player's touches the Shade's gear.
 internal sealed class ShadeGearContact : MonoBehaviour {
  internal Action<ShadeGearContact,Collision> Touched;internal bool Shield;
  void OnCollisionEnter(Collision c){if(Touched!=null)Touched(this,c);}
 }
}

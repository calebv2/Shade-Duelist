using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Alta.Intelligence;
using HarmonyLib;
using MelonLoader;
using UnityEngine;

namespace ShadeDuelistMod {
 // How a Shade looks on this client: the native spectral body turned into a
 // dark shadow with a faint rim, visible from far away (native ghosts fade
 // out past 10 m), glowing eyes, and a spectral material his gear can wear.
 // Colours are in UserData/ShadeDuelist.cfg so they can be tuned in game.
 internal static class ShadeLook {
  internal const string DarkSteel="55232";   // "Darksteel Alloy" (drawn by Usable Darksteel)
  internal const string Valyan="31502";      // "Evinon Steel Alloy": fallback when Darksteel has no look
  static MelonPreferences_Category cat;
  internal static MelonPreferences_Entry<string> BodyColor,EyeColor,TrailColor;
  internal static MelonPreferences_Entry<float> ColorFactor,Emission,Fresnel,ViewDistance,TrailStrength;
  internal static MelonPreferences_Entry<bool> Trails,Eyes;
  static readonly FieldInfo Materials=AccessTools.Field(typeof(PlayerLikeSpectralGhost),"animatingMaterials");
  static readonly FieldInfo BaseMaterial=AccessTools.Field(typeof(PlayerLikeSpectralGhost),"baseMaterial");
  static Material gearShadow,eyeMaterial;static bool logged;

  internal static void Install(){
   try{
    cat=MelonPreferences.CreateCategory("ShadeDuelist","Shade Duelist");
    cat.SetFilePath(Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory,"ShadeDuelist.cfg"),autoload:true);
    BodyColor=cat.CreateEntry("BodyColor","#1A1030",description:"Shade body colour (hex). Native ghosts are #7FE2A9.");
    ColorFactor=cat.CreateEntry("ColorFactor",.85f,description:"How much of the body colour shows (0..1; native 0.16).");
    Emission=cat.CreateEntry("Emission",.35f,description:"Body glow (0..1; native 1).");
    Fresnel=cat.CreateEntry("Fresnel",2.2f,description:"Rim sharpness (native 1; higher = thinner rim).");
    ViewDistance=cat.CreateEntry("ViewDistance",60f,description:"Metres at which the Shade has fully faded out (native ghosts: 10).");
    EyeColor=cat.CreateEntry("EyeColor","#FF2A4A",description:"Eye glow colour (hex).");
    Eyes=cat.CreateEntry("Eyes",true,description:"Glowing eyes.");
    Trails=cat.CreateEntry("Trails",true,description:"Blade trails during his attacks.");
    TrailColor=cat.CreateEntry("TrailColor","#7A3CFF",description:"Blade trail colour (hex).");
    TrailStrength=cat.CreateEntry("TrailStrength",.55f,description:"Blade trail opacity (0..1).");
   }catch(Exception e){Core.Warn("SHADE_CFG_FAILED "+e.Message);}
  }
  static string S(MelonPreferences_Entry<string> e,string d){return e!=null&&!string.IsNullOrEmpty(e.Value)?e.Value:d;}
  static float F(MelonPreferences_Entry<float> e,float d){return e!=null?e.Value:d;}
  static bool B(MelonPreferences_Entry<bool> e,bool d){return e!=null?e.Value:d;}
  // The ghost rebuilt its body materials (outfit packed): recolour at once so no green glow flashes.
  internal static void SetupMaterialsPostfix(PlayerLikeSpectralGhost __instance){
   try{if(__instance==null||__instance.Entity==null)return;var root=__instance.Entity.PrefabRoot??__instance.Entity;var a=root.GetComponent<ShadeAnimator>();if(a!=null&&a.isActiveAndEnabled)a.LookNow();}
   catch(Exception e){Core.Warn("SHADE_LOOK_FAILED "+e.Message);}
  }
  internal static Color Hex(string hex,Color fallback){Color c;return ColorUtility.TryParseHtmlString(hex,out c)?c:fallback;}
  // Solid things he wears (armor) hide where his body has faded out.
  internal static Transform Viewer;// tests: the camera that stands in for the player's eyes
  internal static bool InView(Vector3 at){var cam=Viewer!=null?Viewer:Camera.main!=null?Camera.main.transform:null;if(cam==null)return true;float far=Mathf.Clamp(F(ViewDistance,60),10,200)*.95f;return (cam.position-at).sqrMagnitude<far*far;}
  internal static bool EyesOn {get{return B(Eyes,true);}}
  internal static bool TrailsOn {get{return B(Trails,true);}}
  internal static Color Eye {get{return Hex(S(EyeColor,"#FF2A4A"),new Color(1,.16f,.29f));}}
  internal static Color Trail {get{var c=Hex(S(TrailColor,"#7A3CFF"),new Color(.48f,.24f,1));c.a=Mathf.Clamp01(F(TrailStrength,.55f));return c;}}

  // Spectral materials the ghost built for its body; returns how many it changed.
  internal static int ApplyBody(PlayerLikeSpectralGhost ghost,HashSet<Material> done,float rage){
   if(ghost==null||Materials==null)return 0;
   var list=Materials.GetValue(ghost) as List<Material>;if(list==null)return 0;
   int n=0;var color=Hex(S(BodyColor,"#1A1030"),new Color(.1f,.06f,.19f));
   if(rage>0)color=Color.Lerp(color,new Color(.30f,.03f,.06f),Mathf.Clamp01(rage)*.6f);
   float far=Mathf.Clamp(F(ViewDistance,60),10,200),full=far*.8f;
   foreach(var m in list){
    if(m==null)continue;
    if(!logged&&m.HasProperty("_Color")){logged=true;Core.Log("SHADE_LOOK native color="+m.GetColor("_Color")+" factor="+Get(m,"_Colorfactor")+" emission="+Get(m,"_Emissionfactor")+" fresnel="+Get(m,"_FresnelPower"));}
    bool fresh=done.Add(m);
    if(!fresh)continue;
    Set(m,"_Color",color);
    Set(m,"_Colorfactor",Mathf.Clamp01(F(ColorFactor,.85f)));Set(m,"_Emissionfactor",Mathf.Clamp01(F(Emission,.35f)));Set(m,"_FresnelPower",Mathf.Clamp(F(Fresnel,2.2f),.1f,10));
    Set(m,"_MaxDistanceSquared",far*far);Set(m,"_FullDistanceSquared",full*full);Set(m,"_MinEmissionDistance",far*1.5f);
    n++;
   }
   return n;
  }
  static float Get(Material m,string p){return m.HasProperty(p)?m.GetFloat(p):float.NaN;}
  static void Set(Material m,string p,float v){if(m.HasProperty(p))m.SetFloat(p,v);}
  static void Set(Material m,string p,Color v){if(m.HasProperty(p))m.SetColor(p,v);}

  // Gear that should look spectral like him wears a copy of the ghost material.
  internal static Material GearShadow(){
   if(gearShadow!=null)return gearShadow;
   try{
    foreach(var g in Resources.FindObjectsOfTypeAll<PlayerLikeSpectralGhost>()){
     var b=BaseMaterial!=null?BaseMaterial.GetValue(g) as Material:null;if(b==null)continue;
     gearShadow=new Material(b){name="Shade gear (shadow)"};
     var c=Hex(S(BodyColor,"#1A1030"),new Color(.1f,.06f,.19f));
     Set(gearShadow,"_Color",c);Set(gearShadow,"_Colorfactor",.9f);Set(gearShadow,"_Emissionfactor",.5f);Set(gearShadow,"_FresnelPower",1.6f);
     float far=Mathf.Clamp(F(ViewDistance,60),10,200);Set(gearShadow,"_MaxDistanceSquared",far*far);Set(gearShadow,"_FullDistanceSquared",far*far*.64f);
     break;
    }
   }catch(Exception e){Core.Warn("SHADE_GEAR_SHADOW "+e.Message);}
   return gearShadow;
  }

  // Two small glowing points in the eye sockets.
  internal static GameObject[] MakeEyes(Transform left,Transform right){
   if(!EyesOn||left==null||right==null)return null;
   var c=Eye;if(eyeMaterial==null||eyeMaterial.color!=c)eyeMaterial=ShadeFx.Flat(c);var m=eyeMaterial;if(m==null)return null;
   var made=new GameObject[2];int i=0;
   foreach(var bone in new[]{left,right}){
    var eye=GameObject.CreatePrimitive(PrimitiveType.Sphere);eye.name="Shade eye";
    var col=eye.GetComponent<Collider>();if(col!=null)UnityEngine.Object.Destroy(col);
    eye.transform.SetParent(bone,false);eye.transform.localPosition=Vector3.zero;
    var s=.024f/Mathf.Max(.001f,bone.lossyScale.x);eye.transform.localScale=Vector3.one*s;
    var r=eye.GetComponent<Renderer>();r.sharedMaterial=m;r.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;r.receiveShadows=false;
    made[i++]=eye;
   }
   return made;
  }
 }

 // A ribbon behind the blade while he attacks: the last few tenths of a
 // second of blade positions, fading with age.
 internal sealed class ShadeTrail {
  const int Max=24;const float Life=.16f;
  readonly Vector3[] a=new Vector3[Max],b=new Vector3[Max];readonly float[] at=new float[Max];int count,head;
  GameObject go;Mesh mesh;MeshRenderer renderer;readonly Vector3[] verts=new Vector3[Max*2];readonly Color[] colors=new Color[Max*2];readonly int[] tris=new int[(Max-1)*6];
  internal void Update(bool emit,Vector3 from,Vector3 to,float now){
   if(!ShadeLook.TrailsOn){Clear();return;}
   if(go==null){
    var m=ShadeFx.Additive();if(m==null)return;
    go=new GameObject("Shade blade trail");mesh=new Mesh{name="Shade blade trail"};mesh.MarkDynamic();
    go.AddComponent<MeshFilter>().sharedMesh=mesh;renderer=go.AddComponent<MeshRenderer>();renderer.sharedMaterial=m;
    renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;renderer.receiveShadows=false;
   }
   if(emit){head=(head+1)%Max;a[head]=Vector3.Lerp(from,to,.35f);b[head]=to;at[head]=now;count=Mathf.Min(count+1,Max);}
   int live=0;for(int k=0;k<count;k++){int i=(head-k+Max)%Max;if(now-at[i]>Life)break;live++;}
   if(live<2){renderer.enabled=false;return;}
   renderer.enabled=true;var tint=ShadeLook.Trail;
   for(int k=0;k<live;k++){
    int i=(head-k+Max)%Max;float fade=1-(now-at[i])/Life;fade*=fade;
    verts[k*2]=a[i];verts[k*2+1]=b[i];
    var c=tint;c.a*=fade;colors[k*2]=new Color(c.r,c.g,c.b,c.a*.15f);colors[k*2+1]=c;
   }
   for(int k=live;k<Max;k++){verts[k*2]=verts[k*2+1]=b[head];colors[k*2]=colors[k*2+1]=Color.clear;}
   int t=0;for(int k=0;k<Max-1;k++){int v=k*2;tris[t++]=v;tris[t++]=v+1;tris[t++]=v+2;tris[t++]=v+1;tris[t++]=v+3;tris[t++]=v+2;}
   mesh.vertices=verts;mesh.colors=colors;mesh.triangles=tris;mesh.RecalculateBounds();
  }
  internal void Clear(){count=0;if(renderer!=null)renderer.enabled=false;}
  internal void Destroy(){if(go!=null)UnityEngine.Object.Destroy(go);if(mesh!=null)UnityEngine.Object.Destroy(mesh);go=null;mesh=null;}
 }
}

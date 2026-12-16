using System;
using HarmonyLib;
using UnityEngine;

namespace ShadeDuelistMod {
 // The Shade's energy burst throws the local player back. Players move themselves in this game,
 // so each client applies its own throw: a short hop away from him (the server deals the damage).
 internal static class ShadePush {
  static Vector3 pending;static float pendingUntil;static bool installed,failed;
  internal static void Install(HarmonyLib.Harmony harmony){
   if(installed)return;installed=true;
   try{
    var move=AccessTools.Method(typeof(SmoothLocomotion),"ApplyGravityAndMovement");
    if(move==null){Core.Warn("SHADE_PUSH_UNAVAILABLE movement hook not found");failed=true;return;}
    harmony.Patch(move,postfix:new HarmonyMethod(typeof(ShadePush),nameof(Apply)));
    Core.Log("SHADE_PUSH_READY");
   }catch(Exception e){failed=true;Core.Warn("SHADE_PUSH_UNAVAILABLE "+e.GetBaseException().Message);}
  }
  // How hard a player at this distance from the burst is thrown (m/s along the ground), 0 = out of reach.
  internal static float Force(float distance,float height){
   if(distance>ShadeMoves.BurstRadius||Mathf.Abs(height)>2f)return 0f;
   return Mathf.Lerp(7.5f,4.5f,Mathf.Clamp01(distance/ShadeMoves.BurstRadius));
  }
  internal static void Burst(Vector3 at,bool meant){
   if(failed||!meant)return;
   try{
    var me=PlayerController.Current;if(me==null||!me.IsAlive||me.IsSpirit)return;
    var off=me.PlayerFeetPosition-at;float h=off.y;off.y=0;float d=off.magnitude;
    float f=Force(d,h);if(f<=0)return;
    var dir=d>.05f?off/d:me.transform.forward*-1f;dir.y=0;if(dir.sqrMagnitude<1e-4f)dir=Vector3.back;dir.Normalize();
    pending=dir*f+Vector3.up*2.6f;pendingUntil=Time.unscaledTime+.5f;
    Core.Log("SHADE_PUSH thrown "+f.ToString("0.0")+" m/s from "+d.ToString("0.0")+" m");
   }catch(Exception e){Core.Warn("SHADE_PUSH_FAILED "+e.Message);}
  }
  static void Apply(SmoothLocomotion __instance){
   if(pendingUntil<=0)return;
   try{
    if(Time.unscaledTime>pendingUntil){pendingUntil=0;return;}
    if(__instance==null||__instance.IsDebugMovement)return;
    var c=__instance.Character;if(c==null||!object.ReferenceEquals(c,PlayerController.Current))return;
    __instance.velocity=pending;pendingUntil=0;
   }catch{pendingUntil=0;}
  }
 }

 // Two expanding rings of light, flat to the ground: one at his feet, one at knee height.
 internal sealed class ShadeBurstRing : MonoBehaviour {
  const int Points=64;const float Life=.5f;
  LineRenderer low,high;float born;Color tint;
  internal static void Play(Vector3 at){
   try{
    var m=ShadeFx.Additive();if(m==null)return;
    var go=new GameObject("Shade burst");go.transform.position=at;
    var r=go.AddComponent<ShadeBurstRing>();r.tint=ShadeLook.Eye;r.born=Time.unscaledTime;
    r.low=Ring(go.transform,.10f,m);r.high=Ring(go.transform,.60f,m);r.Draw(0);
   }catch(Exception e){Core.Warn("SHADE_FX_FAILED burst ring: "+e.Message);}
  }
  static LineRenderer Ring(Transform parent,float y,Material m){
   var go=new GameObject("ring");go.transform.SetParent(parent,false);go.transform.localPosition=new Vector3(0,y,0);go.transform.localRotation=Quaternion.Euler(90,0,0);
   var l=go.AddComponent<LineRenderer>();l.useWorldSpace=false;l.loop=true;l.positionCount=Points;l.sharedMaterial=m;
   l.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;l.receiveShadows=false;l.alignment=LineAlignment.TransformZ;l.numCornerVertices=0;
   return l;
  }
  void Update(){
   float t=(Time.unscaledTime-born)/Life;
   if(t>=1f){Destroy(gameObject);return;}
   Draw(t);
  }
  void Draw(float t){
   float e=1f-(1f-t)*(1f-t);
   Set(low,Mathf.Lerp(.4f,ShadeMoves.BurstRadius,e),Mathf.Lerp(.55f,.12f,t),1f-t);
   Set(high,Mathf.Lerp(.3f,ShadeMoves.BurstRadius*.8f,e),Mathf.Lerp(.35f,.08f,t),(1f-t)*.7f);
  }
  void Set(LineRenderer l,float radius,float width,float alpha){
   if(l==null)return;
   for(int i=0;i<Points;i++){float a=i*Mathf.PI*2f/Points;l.SetPosition(i,new Vector3(Mathf.Sin(a)*radius,Mathf.Cos(a)*radius,0));}
   l.startWidth=l.endWidth=width;var c=new Color(tint.r,tint.g,tint.b,alpha);l.startColor=l.endColor=c;
  }
 }
}

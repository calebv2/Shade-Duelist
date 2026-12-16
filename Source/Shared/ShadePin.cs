using Alta.Intelligence;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace ShadeDuelistMod {
 // Holds the Shade's root on the server's motion segment every physics and
 // render step, so native ghost behaviour, navmesh agents and rigidbodies never move
 // him. Clients add their one-way latency and blend away corrections, and
 // keep him above the ground between segment ends.
 [DefaultExecutionOrder(11000)]
 internal sealed class ShadePin : MonoBehaviour {
  PlayerLikeSpectralGhost ghost;Vector3 childPosition;Quaternion childRotation;bool setup;
  ShadeState state;float receivedAt,lead;
  Vector3 offset;int decayFrame=-1;
  Spring ground;bool groundKnown;float nextGround,groundTarget;
  internal float Yaw;
  static readonly System.Reflection.FieldInfo AgentEnabled=AccessTools.Field(typeof(Agent),"isEnabled");
  static readonly object False=false;

  internal void Bind(PlayerLikeSpectralGhost source){
   if(ghost==source&&setup)return;ghost=source;setup=true;
   if(ghost!=null){childPosition=ghost.transform.localPosition;childRotation=ghost.transform.localRotation;}
   foreach(var agent in GetComponentsInChildren<NavMeshAgent>(true))agent.enabled=false;
   foreach(var body in GetComponentsInChildren<Rigidbody>(true)){body.velocity=Vector3.zero;body.angularVelocity=Vector3.zero;body.useGravity=false;body.isKinematic=true;}
  }
  internal ShadeState State {get{return state;}}
  internal void SetState(ShadeState next,float leadSeconds){
   if(next==null)return;float now=Time.unscaledTime;
   bool had=state!=null;var before=had?Position:Vector3.zero;
   state=next;receivedAt=now;lead=Mathf.Clamp(leadSeconds,0,.3f);
   if(!had){Yaw=next.Yaw;offset=Vector3.zero;return;}
   var d=before-Raw(now);offset=d.sqrMagnitude>16f?Vector3.zero:d;
  }
  internal float Elapsed(float now){return state==null?0:state.MotionElapsed+(now-receivedAt)+lead;}
  internal float ActionTime(float now){return state==null?0:(state.ActionElapsed+(now-receivedAt)+lead)*state.ActionSpeed;}
  Vector3 Raw(float now){return state==null?transform.position:ShadeProtocol.SampleMotion(state,Elapsed(now));}
  internal bool Leaping {get{return state!=null&&ShadeProtocol.InLeap(state,Elapsed(Time.unscaledTime));}}
  internal Vector3 Position {
   get{
    float now=Time.unscaledTime;var p=Raw(now)+offset;
    if(groundKnown&&!Leaping&&p.y<ground.X)p.y=ground.X;
    return p;
   }
  }
  internal Vector3 Velocity {
   get{if(state==null)return Vector3.zero;float now=Time.unscaledTime;return (Raw(now+.02f)-Raw(now-.02f))/.04f;}
  }
  void Decay(){
   if(decayFrame==Time.frameCount)return;decayFrame=Time.frameCount;float dt=Mathf.Clamp(Time.unscaledDeltaTime,0,.1f);
   offset*=Mathf.Exp(-dt/.11f);if(offset.sqrMagnitude<1e-6f)offset=Vector3.zero;
   if(state==null)return;float now=Time.unscaledTime;
   if(now>=nextGround){
    nextGround=now+.1f;float y;var raw=Raw(now);
    if(ShadeTerrain.Ground(raw,1.3f,2.5f,out y)){groundTarget=y;if(!groundKnown){groundKnown=true;ground.Reset(y);}}
    else groundKnown=false;
   }
   if(groundKnown)ground.Step(groundTarget,4f,1f,dt);
  }
  internal void Pin(){
   if(state==null)return;Decay();
   if(ghost!=null&&AgentEnabled!=null)AgentEnabled.SetValue(ghost,False);
   transform.SetPositionAndRotation(Position,Quaternion.Euler(0,Yaw,0));
   if(ghost!=null&&ghost.transform!=transform){ghost.transform.localPosition=childPosition;ghost.transform.localRotation=childRotation;}
  }
  void FixedUpdate(){Pin();}void LateUpdate(){Pin();}
 }

 // Ground and line-of-sight queries that ignore anything with a rigidbody
 // (pickups, players, creatures, the Shade's own hit boxes).
 internal static class ShadeTerrain {
  internal const int Mask=(1<<0)|(1<<8)|(1<<10)|(1<<11)|(1<<13);
  static readonly RaycastHit[] hits=new RaycastHit[32];
  internal static bool Ground(Vector3 at,float above,float below,out float y){
   y=at.y;int n=Physics.RaycastNonAlloc(at+Vector3.up*above,Vector3.down,hits,above+below,Mask,QueryTriggerInteraction.Ignore);
   float best=float.PositiveInfinity;
   for(int i=0;i<n;i++){var c=hits[i].collider;if(c==null||c.attachedRigidbody!=null)continue;if(hits[i].distance<best){best=hits[i].distance;y=hits[i].point.y;}}
   return best<float.PositiveInfinity;
  }
  // How far a body of this radius can travel from `from` toward `to` at waist height.
  internal static float Clear(Vector3 from,Vector3 to,float radius,float height){
   var d=to-from;d.y=0;float len=d.magnitude;if(len<1e-3f)return 0;
   var origin=from+Vector3.up*height;int n=Physics.SphereCastNonAlloc(origin,radius,d/len,hits,len,Mask,QueryTriggerInteraction.Ignore);
   float best=len;
   for(int i=0;i<n;i++){var c=hits[i].collider;if(c==null||c.attachedRigidbody!=null)continue;if(hits[i].distance<=0&&hits[i].point==Vector3.zero)continue;if(hits[i].distance<best)best=hits[i].distance;}
   return best;
  }
  internal static bool Sight(Vector3 from,Vector3 to){
   var d=to-from;float len=d.magnitude;if(len<.05f)return true;
   int n=Physics.RaycastNonAlloc(from,d/len,hits,len,Mask,QueryTriggerInteraction.Ignore);
   for(int i=0;i<n;i++){var c=hits[i].collider;if(c!=null&&c.attachedRigidbody==null)return false;}
   return true;
  }
 }

 // Local boxes of colliders, used to know where a held weapon's tip is and
 // (on clients) to test the Shade's blade against what a player holds.
 internal static class ShadeShapes {
  internal static bool LocalBox(Collider c,out Vector3 center,out Vector3 size){
   center=Vector3.zero;size=Vector3.zero;if(c==null)return false;
   var box=c as BoxCollider;if(box!=null){center=box.center;size=box.size;return true;}
   var sphere=c as SphereCollider;if(sphere!=null){center=sphere.center;size=Vector3.one*sphere.radius*2;return true;}
   var capsule=c as CapsuleCollider;if(capsule!=null){center=capsule.center;float r=capsule.radius*2;size=new Vector3(r,r,r);size[capsule.direction]=Mathf.Max(capsule.height,r);return true;}
   var mesh=c as MeshCollider;if(mesh!=null&&mesh.sharedMesh!=null){var b=mesh.sharedMesh.bounds;center=b.center;size=b.size;return true;}
   return false;
  }
  // Bounds of all the item's colliders in the item's own space.
  internal static bool ItemBounds(Transform item,System.Collections.Generic.IEnumerable<Collider> colliders,out Bounds bounds){
   bounds=new Bounds();bool any=false;
   foreach(var c in colliders){
    Vector3 center,size;if(c==null||c.isTrigger||!LocalBox(c,out center,out size))continue;
    var t=c.transform;var h=size*.5f;
    for(int i=0;i<8;i++){
     var corner=center+new Vector3((i&1)==0?-h.x:h.x,(i&2)==0?-h.y:h.y,(i&4)==0?-h.z:h.z);
     var local=item.InverseTransformPoint(t.TransformPoint(corner));
     if(!any){bounds=new Bounds(local,Vector3.zero);any=true;}else bounds.Encapsulate(local);
    }
   }
   return any;
  }
 }
}

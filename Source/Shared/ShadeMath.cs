using UnityEngine;

namespace ShadeDuelistMod {
 internal enum EaseKind : byte {Linear=0,Smooth=1,In=2,Out=3,InHard=4,OutHard=5,Snap=6,Hold=7}

 // Game-type-free maths shared by the server brain, the client animator and
 // the offline preview render.
 internal static class ShadeMath {
  internal static float Smooth(float t){t=Mathf.Clamp01(t);return t*t*(3-2*t);}
  internal static float Smoother(float t){t=Mathf.Clamp01(t);return t*t*t*(t*(t*6-15)+10);}
  internal static float Ease(EaseKind kind,float t){
   t=Mathf.Clamp01(t);
   switch(kind){
    case EaseKind.Smooth:return t*t*(3-2*t);
    case EaseKind.In:return t*t;
    case EaseKind.Out:return 1-(1-t)*(1-t);
    case EaseKind.InHard:return t*t*t;
    case EaseKind.OutHard:{float u=1-t;return 1-u*u*u;}
    // Fast start, small overshoot, settle: weapon snapping into a guard.
    case EaseKind.Snap:{float u=1-t;return 1-u*u*u*(1+2.2f*t);}
    case EaseKind.Hold:return 0;
    default:return t;
   }
  }
  internal static float Remap(float a,float b,float t){return b<=a?(t>=b?1:0):Mathf.Clamp01((t-a)/(b-a));}

  // Catmull-Rom through p1->p2 with p0/p3 as neighbours (centripetal-ish: uniform is fine for
  // the short, evenly timed keys used here).
  internal static Vector3 CatmullRom(Vector3 p0,Vector3 p1,Vector3 p2,Vector3 p3,float t){
   float t2=t*t,t3=t2*t;
   return .5f*((2*p1)+(-p0+p2)*t+(2*p0-5*p1+4*p2-p3)*t2+(-p0+3*p1-3*p2+p3)*t3);
  }

  internal static Vector3 SafeNormal(Vector3 v,Vector3 fallback){float m=v.magnitude;return m>1e-5f?v/m:fallback;}
  internal static Vector3 Perp(Vector3 v,Vector3 axis,Vector3 fallback){var p=Vector3.ProjectOnPlane(v,axis);return p.sqrMagnitude>1e-6f?p.normalized:SafeNormal(Vector3.ProjectOnPlane(fallback,axis),Vector3.up);}

  // Rotation whose local +Y is `up` and local +X is as close as possible to `x`.
  internal static Quaternion FromYX(Vector3 up,Vector3 x){
   up=SafeNormal(up,Vector3.up);x=Perp(x,up,Vector3.right);
   return Quaternion.LookRotation(Vector3.Cross(x,up),up);
  }

  internal static float WrapYaw(float yaw){yaw%=360f;return yaw<0?yaw+360f:yaw;}
  internal static float YawOf(Vector3 v){return Mathf.Atan2(v.x,v.z)*Mathf.Rad2Deg;}
  internal static Vector3 Flat(Vector3 v){v.y=0;return v;}
  internal static float FlatDistance(Vector3 a,Vector3 b){a.y=0;b.y=0;return Vector3.Distance(a,b);}

  // Closest points between segments p1q1 and p2q2 (Ericson). Returns squared distance.
  internal static float SegmentSegment(Vector3 p1,Vector3 q1,Vector3 p2,Vector3 q2,out float s,out float t){
   Vector3 d1=q1-p1,d2=q2-p2,r=p1-p2;float a=Vector3.Dot(d1,d1),e=Vector3.Dot(d2,d2),f=Vector3.Dot(d2,r);
   const float eps=1e-8f;
   if(a<=eps&&e<=eps){s=t=0;return Vector3.Dot(r,r);}
   if(a<=eps){s=0;t=Mathf.Clamp01(f/e);}
   else{
    float c=Vector3.Dot(d1,r);
    if(e<=eps){t=0;s=Mathf.Clamp01(-c/a);}
    else{
     float b=Vector3.Dot(d1,d2),denom=a*e-b*b;
     s=denom>eps?Mathf.Clamp01((b*f-c*e)/denom):0;
     t=(b*s+f)/e;
     if(t<0){t=0;s=Mathf.Clamp01(-c/a);}else if(t>1){t=1;s=Mathf.Clamp01((b-c)/a);}
    }
   }
   var c1=p1+d1*s;var c2=p2+d2*t;return (c1-c2).sqrMagnitude;
  }
  internal static float PointSegment(Vector3 p,Vector3 a,Vector3 b,out float t){
   var ab=b-a;float l=ab.sqrMagnitude;t=l>1e-8f?Mathf.Clamp01(Vector3.Dot(p-a,ab)/l):0;
   return (a+ab*t-p).sqrMagnitude;
  }

  // Segment against an oriented box given as world centre, rotation and half extents (inflated
  // by radius). Returns the entry parameter along the segment, or -1.
  internal static float SegmentBox(Vector3 a,Vector3 b,Vector3 center,Quaternion rotation,Vector3 half,float radius){
   var inv=Quaternion.Inverse(rotation);var p=inv*(a-center);var d=inv*(b-a);
   float tmin=0,tmax=1;
   for(int i=0;i<3;i++){
    float h=half[i]+radius,pi=p[i],di=d[i];
    if(Mathf.Abs(di)<1e-7f){if(pi<-h||pi>h)return -1;continue;}
    float t1=(-h-pi)/di,t2=(h-pi)/di;if(t1>t2){float x=t1;t1=t2;t2=x;}
    if(t1>tmin)tmin=t1;if(t2<tmax)tmax=t2;if(tmin>tmax)return -1;
   }
   return tmin;
  }

  // Two-bone IK: rotates `upper` and `lower` so `end` lands on target, bending toward pole.
  internal static void Reach(Transform upper,Transform lower,Transform end,Vector3 target,Vector3 pole){
   if(upper==null||lower==null||end==null)return;
   var start=upper.position;float a=Vector3.Distance(start,lower.position),b=Vector3.Distance(lower.position,end.position);
   if(a<.001f||b<.001f)return;
   var delta=target-start;if(delta.sqrMagnitude<1e-6f)return;var dir=delta.normalized;
   float d=Mathf.Clamp(delta.magnitude,Mathf.Abs(a-b)+.002f,a+b-.002f);
   float along=(a*a-b*b+d*d)/(2*d);float height=Mathf.Sqrt(Mathf.Max(0,a*a-along*along));
   var bend=Vector3.ProjectOnPlane(pole,dir);
   bend=bend.sqrMagnitude>1e-6f?bend.normalized:Vector3.Cross(dir,Vector3.right).normalized;
   var joint=start+dir*along+bend*height;
   upper.rotation=Quaternion.FromToRotation(lower.position-start,joint-start)*upper.rotation;
   lower.rotation=Quaternion.FromToRotation(end.position-lower.position,start+dir*d-lower.position)*lower.rotation;
  }

  // Rotates bone (from its rest local rotation) by yaw/pitch/roll about the body's axes.
  internal static void Pose(Transform bone,Quaternion rest,Transform body,float pitch,float yaw,float roll){
   if(bone==null||bone.parent==null)return;
   bone.rotation=Quaternion.AngleAxis(yaw,body.up)*Quaternion.AngleAxis(pitch,body.right)*Quaternion.AngleAxis(roll,body.forward)*(bone.parent.rotation*rest);
  }
  internal static void PoseAxes(Transform bone,Quaternion rest,Vector3 up,Vector3 right,Vector3 forward,float pitch,float yaw,float roll){
   if(bone==null||bone.parent==null)return;
   bone.rotation=Quaternion.AngleAxis(yaw,up)*Quaternion.AngleAxis(pitch,right)*Quaternion.AngleAxis(roll,forward)*(bone.parent.rotation*rest);
  }
 }

 // Damped spring on a float or a vector. Semi-implicit, substepped, so it
 // stays stable at any frame rate.
 internal struct Spring {
  internal float X,V;
  internal void Step(float target,float frequency,float damping,float dt){
   if(dt<=0)return;float w=2*Mathf.PI*frequency;int n=Mathf.Clamp(Mathf.CeilToInt(dt/(1f/240f)),1,16);float h=dt/n;
   for(int i=0;i<n;i++){float a=-w*w*(X-target)-2*damping*w*V;V+=a*h;X+=V*h;}
  }
  internal void Kick(float impulse){V+=impulse;}
  internal void Reset(float value){X=value;V=0;}
 }
 internal struct Spring3 {
  internal Vector3 X,V;
  internal void Step(Vector3 target,float frequency,float damping,float dt){
   if(dt<=0)return;float w=2*Mathf.PI*frequency;int n=Mathf.Clamp(Mathf.CeilToInt(dt/(1f/240f)),1,16);float h=dt/n;
   for(int i=0;i<n;i++){var a=-w*w*(X-target)-2*damping*w*V;V+=a*h;X+=V*h;}
  }
  internal void Kick(Vector3 impulse){V+=impulse;}
  internal void Reset(Vector3 value){X=value;V=Vector3.zero;}
 }

 // Deterministic hash noise so idle motion differs per Shade but needs no state.
 internal static class ShadeNoise {
  internal static float Wave(float t,float seed){
   return .5f*Mathf.Sin(t*1.00f+seed*1.7f)+.3f*Mathf.Sin(t*2.13f+seed*3.1f)+.2f*Mathf.Sin(t*3.71f+seed*5.3f);
  }
 }
}

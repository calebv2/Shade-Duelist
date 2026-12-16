using UnityEngine;

namespace ShadeDuelistMod {
 // The Shade binds this adapter. These are the native open-eye
 // keyframe rotations shared by ATT's eight body-type clips and by time 0
 // of blink_L/blink_R, not guessed lid offsets or global blink patches.
 internal sealed class ShadeEyePose {
  static readonly Quaternion LeftOpen=new Quaternion(.09199221f,-.13806877f,.8742936f,.45616364f);
  static readonly Quaternion RightOpen=new Quaternion(-.13806877f,-.09199221f,-.45616364f,.8742936f);
  Transform left,right;
  internal void Bind(Transform rigRoot){
   Clear();if(rigRoot==null)return;
   foreach(var bone in rigRoot.GetComponentsInChildren<Transform>(true)){
    string name=ShadeBones.Name(bone);
    if(name=="eyelidRoot_L_jnt")left=bone;
    else if(name=="eyelidRoot_R_jnt")right=bone;
   }
   Apply();
  }
  internal void Apply(){
   // Absolute local rotations are independent of look/head motion, body
   // scaling and camera/eye count. No Animator time advances here.
   if(left!=null)left.localRotation=LeftOpen;
   if(right!=null)right.localRotation=RightOpen;
  }
  internal void Clear(){left=null;right=null;}
 }
}

using Alta.Character;
using Alta.Customization;
using UnityEngine;

namespace ShadeDuelistMod {
 // The native PC body type is an Animator pose, separate from the packed
 // outfit mesh. Evaluate it only during rig binding, never per-eye rendering.
 internal static class ShadeBodyPose {
  static readonly string[] States={"F_small","M_small","F_medium","M_medium","F_buff","M_buff","F_large","M_large"};
  internal static int Requested(CharacterDummy dummy){
   if(dummy==null)return -1;
   if(dummy.CosmeticPacker!=null)return dummy.CosmeticPacker.BodyTypeIndex;
   var animator=dummy.Animator;
   return animator==null||animator.runtimeAnimatorController==null?-1:animator.GetInteger(CosmeticBodyType.BodyType);
  }
  internal static bool TryApply(Animator animator,int index){
   // Geometry-only native-rig fixtures have no Animator. A real Animator
   // without its controller is still loading and must not be frozen early.
   if(animator==null)return index==-1;
   if(animator.runtimeAnimatorController==null||index<0||index>=States.Length)return false;
   int state=Animator.StringToHash(States[index]);
   bool enabled=animator.enabled;var culling=animator.cullingMode;
   float[] secondaryWeights=null;
   try{
    animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;animator.enabled=true;
    if(!animator.isInitialized){animator.Rebind();animator.Update(0f);}
    if(animator.layerCount==0)return false;
    int fullState=Animator.StringToHash(animator.GetLayerName(0)+"."+States[index]);
    if(!animator.HasState(0,state)&&!animator.HasState(0,fullState))return false;
    // Native breathing, face and blink layers can overwrite body-bone values
    // while this worker owns a frozen Animator. Sample only the selected
    // body layer, then restore this Animator's original layer weights.
    secondaryWeights=new float[animator.layerCount-1];
    for(int layer=1;layer<animator.layerCount;layer++){
     secondaryWeights[layer-1]=animator.GetLayerWeight(layer);animator.SetLayerWeight(layer,0);
    }
    foreach(var parameter in animator.parameters)if(parameter.type==AnimatorControllerParameterType.Trigger&&
      (parameter.name=="LeftEyeBlink"||parameter.name=="RightEyeBlink"))animator.ResetTrigger(parameter.nameHash);
    CosmeticBodyType.ApplyToAnimator(animator,index);
    return animator.GetCurrentAnimatorStateInfo(0).shortNameHash==state;
   }finally{
    if(secondaryWeights!=null)for(int layer=1;layer<=secondaryWeights.Length;layer++)animator.SetLayerWeight(layer,secondaryWeights[layer-1]);
    animator.enabled=enabled;animator.cullingMode=culling;
   }
  }
 }
}

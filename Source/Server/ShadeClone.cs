using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Alta.Customization;
using Alta.Intelligence;
using Alta.Networking;
using HarmonyLib;
using UnityEngine;

namespace ShadeDuelistMod {
 // Server side of a Shade's body: brain off, kinematic, damage routed to the
 // Shade's own health, dressed as his challenger. Movement comes from ShadePin.
 internal sealed class ShadeClone : MonoBehaviour {
  PlayerLikeSpectralGhost ghost;NetworkEntity root;PlayerCharacterCustomizationManager manager;MethodSync syncBody;
  AddressableSession session;Task sessionReady;bool sessionError;ShadeOutfit pending;Task<bool> loading;
  internal ShadeUnit Unit;
  internal uint Identifier {get{return ghost!=null&&ghost.Entity!=null?ghost.Entity.Identifier:0u;}}
  internal NetworkEntity Root {get{return root;}}
  internal PlayerLikeSpectralGhost Ghost {get{return ghost;}}
  internal ShadePin Pin {get;private set;}

  internal bool Configure(ShadeUnit unit,PlayerLikeSpectralGhost source,NetworkEntity spawned){
   Unit=unit;ghost=source;root=spawned.PrefabRoot??spawned;
   if(root.Prefab!=null)root.Prefab.SaveMode=ATT.Saving.SaveMode.Ignore;
   Pin=root.gameObject.GetComponent<ShadePin>()??root.gameObject.AddComponent<ShadePin>();
   Pin.Bind(ghost);
   if(ghost==null)return false;
   ShadeGhostPatch.Disable(ghost);ghost.CancelCurrentAction();
   manager=AccessTools.Field(typeof(PlayerLikeSpectralGhost),"manager").GetValue(ghost) as PlayerCharacterCustomizationManager;
   syncBody=AccessTools.Field(typeof(PlayerLikeSpectralGhost),"syncBody").GetValue(ghost) as MethodSync;
   FieldInfo materials=AccessTools.Field(typeof(PlayerLikeSpectralGhost),"animatingMaterials");
   if(materials!=null&&materials.GetValue(ghost)==null)materials.SetValue(ghost,new List<Material>());
   if(manager!=null&&session==null){session=new AddressableSession();sessionReady=manager.Cosmetics.StartSession(session);}
   return manager!=null&&syncBody!=null&&ShadeHealth.Register(this,ghost,root);
  }
  internal void Dress(ShadeOutfit outfit){if(outfit!=null)pending=outfit;}
  internal void Despawn(){ShadeHealth.Unregister(this);if(root==null||root.IsBeingDestroyed)return;root.SceneDestroy();}
  void Update(){
   if(sessionReady!=null){if(!sessionReady.IsCompleted)return;if(sessionReady.IsFaulted||sessionReady.IsCanceled){if(!sessionError){sessionError=true;Core.Warn("SHADE_OUTFIT_SESSION_FAILED "+sessionReady.Exception);}return;}}
   if(loading!=null){
    if(!loading.IsCompleted)return;
    bool dressed=!loading.IsFaulted&&!loading.IsCanceled&&loading.Result;loading=null;
    if(dressed)syncBody.SendToChunks();
    Core.Log(dressed?"SHADE_DRESSED id="+Identifier:"SHADE_DRESS_FAILED id="+Identifier);
   }
   if(pending==null||manager==null||syncBody==null)return;
   var outfit=pending;pending=null;
   loading=CustomizationWrapperSerializer.LoadAsync(manager.Cosmetics,outfit.Data,outfit.Bytes);
  }
  void OnDestroy(){ShadeHealth.Unregister(this);if(session==null)return;if(manager!=null)manager.Cosmetics.StopSession(session);session.Dispose();session=null;}
 }
}

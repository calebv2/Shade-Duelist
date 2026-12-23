using Alta.Networking;
using HarmonyLib;
using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(ShadeDuelistMod.Core),"ShadeDuelist",ShadeDuelistMod.Core.Version,"caleb")]
[assembly: MelonAdditionalDependencies("SyncLib")]
[assembly: MelonGame("Alta","A Township Tale")]

namespace ShadeDuelistMod {
 // One mod, built twice: /define:SERVER for the dedicated server, /define:CLIENT
 // for players. The server owns every Shade: where he is, what he does, his
 // health and every hit. Clients draw him (sword, shield, procedural body),
 // judge his strikes against their own player and report what touched him.
 public sealed class Core : MelonMod {
  internal const string Version="0.4.13";
  internal static Core Instance;
#if SERVER
  internal ShadeServer Server;
  internal ArenaTrial Trial;
#else
  internal readonly ShadeClientNet Net=new ShadeClientNet();
#endif
  public override void OnInitializeMelon(){
#if SERVER
   if(!Application.isBatchMode)return;
#else
   if(Application.isBatchMode)return;
#endif
   Instance=this;
   ArenaPrefab.Install();
#if SERVER
   Server=new ShadeServer();
   Alta.Console.CommandService.CommandCollection.Collect(typeof(ShadeCommands).Assembly);
   HarmonyInstance.Patch(AccessTools.Method(typeof(ATT.Character.QuickAccessMenu.CommandSync),"SyncCommand"),postfix:new HarmonyMethod(typeof(ShadeCommandPatch),"SyncCommandPostfix"));
   HarmonyInstance.Patch(AccessTools.Method(typeof(Alta.Intelligence.PlayerLikeSpectralGhost),"InitializeAi"),prefix:new HarmonyMethod(typeof(ShadeGhostPatch),"InitializePrefix"));
   HarmonyInstance.Patch(AccessTools.Method(typeof(Alta.Intelligence.PlayerLikeSpectralGhost),"Randomize"),prefix:new HarmonyMethod(typeof(ShadeGhostPatch),"RandomizePrefix"));
   HarmonyInstance.Patch(AccessTools.Method(typeof(Alta.Intelligence.Phantom),"FadeOnDay"),prefix:new HarmonyMethod(typeof(ShadeGhostPatch),"FadeOnDayPrefix"));
   ShadeHealth.Install(HarmonyInstance);
   ArenaLoss.Install(HarmonyInstance);
   Trial=new ArenaTrial(Server);
#else
   HarmonyInstance.Patch(AccessTools.Method(typeof(PlayerTextMessage),"Serialize"),postfix:new HarmonyMethod(typeof(ShadeMessagePatch),"SerializedPostfix"));
   HarmonyInstance.Patch(AccessTools.Method(typeof(PlayerMessageDisplay),"Display",new[]{typeof(string),typeof(float),typeof(DisplayMessageType)}),prefix:new HarmonyMethod(typeof(ShadeMessagePatch),"DisplayPrefix"));
   ShadeLook.Install();
   ArenaSound.Install(HarmonyInstance);ShadePush.Install(HarmonyInstance);
   HarmonyInstance.Patch(AccessTools.Method(typeof(Alta.Intelligence.PlayerLikeSpectralGhost),"SetupMaterials"),postfix:new HarmonyMethod(typeof(ShadeLook),"SetupMaterialsPostfix"));
#endif
   LoggerInstance.Msg("ShadeDuelist "+Version+" initialized ("+(Application.isBatchMode?"server":"client")+").");
  }
  public override void OnDeinitializeMelon(){if(Instance==this)ArenaPrefab.Uninstall();}
  public override void OnUpdate(){
   if(Instance!=this)return;
#if SERVER
   if(NetworkSceneManager.IsServer){ArenaRopeBlock.TryInstall(HarmonyInstance);Server.Update();Trial.Update();}
#else
   Net.Update();ArenaClient.Update();ShadeView.Update();ShadeFx.Update();ArenaSound.Update();
#endif
  }
#if SERVER
  public override void OnApplicationQuit(){if(Instance==this&&Server!=null)Server.SaveNow();}
#endif
  internal static void Log(string message){if(Instance!=null)Instance.LoggerInstance.Msg(message);}
  internal static void Warn(string message){if(Instance!=null)Instance.LoggerInstance.Warning(message);}
 }
}
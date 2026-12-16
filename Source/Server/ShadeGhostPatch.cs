using Alta.Intelligence;
using HarmonyLib;

namespace ShadeDuelistMod {
 // A Shade is a native spectral-ghost body with its own behaviour switched off, never
 // randomized and never faded out by daylight. This mod moves and fights it.
 internal static class ShadeGhostPatch {
  internal static bool Spawning;
  static readonly System.Reflection.FieldInfo IsEnabled=AccessTools.Field(typeof(Agent),"isEnabled");
  internal static void InitializePrefix(Agent __instance){if(Spawning)Disable(__instance);}
  internal static bool RandomizePrefix(Agent __instance){return !IsShade(__instance);}
  internal static bool FadeOnDayPrefix(Agent __instance){return !IsShade(__instance);}
  internal static void Disable(Agent agent){if(agent!=null&&IsEnabled!=null)IsEnabled.SetValue(agent,false);}
  static bool IsShade(Agent agent){return Spawning||(agent!=null&&agent.GetComponentInParent<ShadeClone>()!=null);}
 }
}

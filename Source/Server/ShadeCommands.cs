using System;
using System.Globalization;
using System.Linq;
using ATT.Character.QuickAccessMenu;
using Alta.Api.DataTransferModels.Models.Responses;
using Alta.Console;
using Alta.Networking;
using HarmonyLib;

namespace ShadeDuelistMod {
 // Console commands (dashboard / bot console). Players are named by exact
 // username or numeric user id; quote names that contain spaces.
 [Module("shade","Shade Duelist: place and tune shadow duelists")]
 [ServerOnly]
 [GroupPermission(GroupPermissions.Console)]
 public static class ShadeCommands {
  static ShadeServer S {get{return Core.Instance==null?null:Core.Instance.Server;}}
  const string NotReady="Shade Duelist server is not ready.";

  [Command("arena","Hearthring: status, place <player> [difficulty] at the arrival point, remove while empty, history [count] of past fights, or loot (the loot table and whether it works)")]
  public static string Arena(string action="status",string player="",int difficulty=3){
   if(S==null||Core.Instance.Trial==null)return NotReady;
   try{
    var trial=Core.Instance.Trial;
    switch((action??"").Trim().ToLowerInvariant()){
     case "status":return trial.Status();
     case "place":Player p;string why;if(!Find(player,out p,out why))return why;return trial.Place(p,difficulty);
     case "appearance":return trial.Appearance(player);
     case "remove":return trial.Remove();
     case "loot":return ArenaRewards.Report();
     case "leaderboard":if((player??"").Trim().ToLowerInvariant()=="post"){ArenaLeaderboard.Refresh(true);return "Posting a new leaderboard message to Discord.\n"+ArenaLeaderboard.Show();}return ArenaLeaderboard.Show();
     case "history":{int n;return ArenaHistory.Recent(int.TryParse(player,out n)&&n>0?Math.Min(n,100):10);}
     default:return "shade arena status | shade arena place <player> [1-5] | shade arena appearance <id> | shade arena remove | shade arena history [count] | shade arena loot | shade arena leaderboard [post]";
    }
   }catch(Exception e){return "Hearthring: "+e.Message;}
  }
  [Command("place","Place a Shade where a player stands, facing where they look (difficulty 1-5, default 3)")]
  public static string Place(string player,int difficulty=3){Player p;string e;return S==null?NotReady:!Find(player,out p,out e)?e:S.Place(p,Math.Max(1,Math.Min(5,difficulty)));}
  [Command("list","List every Shade post and what he is doing")]
  public static string List(){return S==null?NotReady:S.List();}
  [Command("remove","Remove a Shade post by id")]
  public static string Remove(int id){return S==null?NotReady:S.Remove(id);}
  [Command("move","Move a Shade's post to where a player stands")]
  public static string Move(int id,string player){Player p;string e;return S==null?NotReady:!Find(player,out p,out e)?e:S.Move(id,p);}
  [Command("set","Change a Shade: difficulty, health, damage, respawn, leash, aggro, mirror, name, enabled, outfit")]
  public static string Set(int id,string key,string value){return S==null?NotReady:S.Set(id,key,value);}
  [Command("outfit","Dress a Shade (as a shadow) in an online player's current outfit (clothes and hair) and keep it")]
  public static string Outfit(int id,string player){Player p;string e;return S==null?NotReady:!Find(player,out p,out e)?e:S.Outfit(id,p);}
  [Command("gear","Give a Shade what a player is holding: weapon (right hand) and shield (left hand), crafted parts and metals included")]
  public static string Gear(int id,string player){Player p;string e;return S==null?NotReady:!Find(player,out p,out e)?e:S.Gear(id,p);}
  [Command("sword","Set a Shade's weapon: longsword (Darksteel unless you name a metal), katana, shortsword, any item name or hash, or default; optional metal (darksteel, valyan, mythril, iron, gold...) and look (steel, dark, shadow)")]
  public static string Sword(int id,string item,string metal="",string look=""){return S==null?NotReady:S.Hold(id,false,item,metal,look);}
  [Command("shield","Set a Shade's shield: shield (large metal), small, rusty, none, any item name or hash, or default; optional metal and look (steel, dark, shadow)")]
  public static string Shield(int id,string item,string metal="",string look=""){return S==null?NotReady:S.Hold(id,true,item,metal,look);}
  [Command("armor","Put Player Armor on a Shade: an online player's name or id copies what they wear (metals included); or a set: metal, leather, woodland, hebios, mushroom, wyrm, crystal wyrm, fire wyrm, forgeguard, blight ripper, flight suit; a helmet (newsboy, bucket, spriggull, cauldron, sallet) or 'no helmet' changes only the head; default = the full Blight Ripper set; none removes it. Optional material for crafted sets (evinon, iron, gold, mythril...)")]
  public static string Armor(int id,string what,string material=""){return S==null?NotReady:S.Armor(id,what,material);}
  [Command("respawn","Bring a Shade (id) or all Shades back now, rising at their posts")]
  public static string Respawn(string which){return S==null?NotReady:S.Respawn((which??"").Trim().ToLowerInvariant());}
  [Command("enable","Turn Shades on")]
  public static string Enable(){return S==null?NotReady:S.Enable(true);}
  [Command("disable","Turn Shades off and remove their bodies")]
  public static string Disable(){return S==null?NotReady:S.Enable(false);}
  [Command("requiremod","on: only players with the client mod can wake and fight Shades (default). off: anyone can.")]
  public static string RequireMod(string onOff){var v=(onOff??"").Trim().ToLowerInvariant();return S==null?NotReady:S.RequireMod(v=="on"||v=="true"||v=="yes"||v=="1");}
  [Command("refdamage","How much native weapon damage counts as one standard hit on a Shade (default 4)")]
  public static string RefDamage(float damage){return S==null?NotReady:S.RefDamage(damage);}
  [Command("reload","Reload posts.json after editing it by hand")]
  public static string Reload(){return S==null?NotReady:S.Reload();}
  [Command("status","Mod version, posts and players running the client mod")]
  public static string Status(){return S==null?NotReady:S.Status();}
  [Command("ghosts","List the spectral ghosts on the server (Shades, vendor, RepairShop workers, wild, frozen)")]
  public static string Ghosts(){return S==null?NotReady:S.Ghosts(false);}
  [Command("clearghosts","Remove frozen spectral ghosts (brain off) that belong to no mod")]
  public static string ClearGhosts(){return S==null?NotReady:S.Ghosts(true);}

  static bool Find(string selector,out Player player,out string error){
   player=null;error=null;
   if(string.IsNullOrWhiteSpace(selector)){error="Give an online player's exact username or user id.";return false;}
   string q=selector.Trim();int id;bool byId=int.TryParse(q,NumberStyles.None,CultureInfo.InvariantCulture,out id);
   var matches=Player.AllPlayers.OfType<Player>().Where(p=>p!=null&&p.UserInfo!=null&&p.PlayerController!=null&&(byId?p.UserInfo.Identifier==id:string.Equals(p.UserInfo.Username,q,StringComparison.OrdinalIgnoreCase))).ToArray();
   if(matches.Length==0){error="No online player matched \""+q+"\". Use the exact username or user id; quote names with spaces.";return false;}
   if(matches.Length>1){error="That name matches more than one player. Use the user id.";return false;}
   player=matches[0];return true;
  }
 }

 // Clients speak on the silent command channel: "shadeduelist ping <nonce>"
 // to register, "shadeduelist r ..." to report what touched what.
 internal static class ShadeCommandPatch {
  static readonly System.Reflection.FieldInfo CommandField=AccessTools.Field(typeof(CommandSync),"commandToSync");
  internal static void SyncCommandPostfix(CommandSync __instance,object player){
   if(!NetworkSceneManager.IsServer||Core.Instance==null||Core.Instance.Server==null||player==null)return;
   var words=ShadeProtocol.Words(CommandField==null?null:CommandField.GetValue(__instance) as string);if(words==null)return;
   var property=AccessTools.Property(player.GetType(),"PlayerController");
   var controller=property==null?null:property.GetValue(player,null) as PlayerController;
   if(controller==null||controller.NetworkPlayer==null)return;
   string nonce;ShadeProtocol.Report report;
   if(ShadeProtocol.TryPing(words,out nonce))Core.Instance.Server.Register(controller.NetworkPlayer,nonce);
   else if(ShadeProtocol.TryReport(words,out report))Core.Instance.Server.Receive(controller.NetworkPlayer,report);
   else{uint id;if(ShadeProtocol.TryGearRequest(words,out id))Core.Instance.Server.SendGear(controller.NetworkPlayer,id);}
  }
 }
}
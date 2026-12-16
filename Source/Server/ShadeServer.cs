using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Alta.Networking;
using UnityEngine;

namespace ShadeDuelistMod {
 // Every Shade on the server, the players running the client mod, and the
 // console's view of it all.
 public sealed partial class ShadeServer {
  internal const float BroadcastRadius=160f;
  sealed class Client {internal Player Player;internal float Seen;internal float WindowStart;internal int InWindow;internal bool Arena;}

  readonly ShadePostStore store=new ShadePostStore(Path.Combine(ShadeFiles.Folder,"posts.json"));
  readonly Dictionary<int,ShadeUnit> units=new Dictionary<int,ShadeUnit>();
  readonly Dictionary<int,Client> clients=new Dictionary<int,Client>();
  readonly Dictionary<int,ShadeSeen> seen=new Dictionary<int,ShadeSeen>();
  bool loaded,dirty,loadFailed;float nextSave,nextSweep,nextStatus,nextSeen,nextClientSweep,nextUpdateWarn;
  readonly HashSet<int> live=new HashSet<int>();readonly List<int> drop=new List<int>();readonly List<Vector3> bodies=new List<Vector3>();
  static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
  internal ShadeSettings Settings {get{return store.Data;}}

  void EnsureLoaded(){
   if(loaded)return;loaded=true;string error;
   if(!store.TryLoad(out error)){loadFailed=true;Core.Warn("SHADE_POSTS_LOAD_FAILED "+error+" (no Shades until posts.json loads; fix it, then: shade reload)");return;}
   foreach(var p in store.Data.posts)units[p.id]=new ShadeUnit(this,p);
   Core.Log("SHADE_LOADED posts="+units.Count+" folder="+ShadeFiles.Folder);
  }
  internal void SaveNow(){
   if(!loaded||loadFailed||!dirty)return;string error;
   if(store.TrySave(out error))dirty=false;else Core.Warn("SHADE_POSTS_SAVE_FAILED "+error);
  }
  internal void MarkDirty(){dirty=true;nextSave=Mathf.Min(nextSave,Time.unscaledTime+2f);}

  internal void Update(){
   EnsureLoaded();float now=Time.unscaledTime,dt=Mathf.Clamp(Time.unscaledDeltaTime,0,.25f);
   if(now>=nextClientSweep){nextClientSweep=now+1f;foreach(var key in clients.Where(p=>p.Value.Player==null||p.Value.Player.PlayerController==null||now-p.Value.Seen>45).Select(p=>p.Key).ToArray())clients.Remove(key);}
   UpdateSeen(now);
   foreach(var u in units.Values)TickUnit(u,now,dt);
   if(arenaFighter!=null)TickUnit(arenaFighter,now,dt);
   if(now>=nextSweep){nextSweep=now+5f;ShadeBodies.Sweep(CurrentBodies(),"not a current Shade body");}
   if(now>=nextSave){nextSave=now+10f;SaveNow();}
   if(now>=nextStatus){nextStatus=now+120f;if(units.Count>0)Core.Log("SHADE_STATUS posts="+units.Count+" spawned="+units.Values.Count(u=>u.Entity!=null)+" dueling="+units.Values.Count(u=>u.Mode==ShadeMode.Duel)+" clients="+clients.Count);}
  }
  void TickUnit(ShadeUnit u,float now,float dt){
   try{u.Update(now,dt);}catch(Exception e){if(now>=nextUpdateWarn){nextUpdateWarn=now+10f;Core.Warn("SHADE_UPDATE_FAILED post="+u.Post.id+" "+e);}}
  }
  HashSet<NetworkEntity> CurrentBodies(){
   var current=new HashSet<NetworkEntity>(units.Values.Select(u=>u.Entity).Where(e=>e!=null));
   if(arenaFighter!=null&&arenaFighter.Entity!=null)current.Add(arenaFighter.Entity);
   return current;
  }
  ShadeUnit BodyWithId(uint id){
   if(id==0)return null;
   if(arenaFighter!=null&&arenaFighter.Id==id)return arenaFighter;
   foreach(var unit in units.Values)if(unit.Id==id)return unit;
   return null;
  }

  // ---------------------------------------------------------------- players
  internal static IEnumerable<Player> Players(){return Player.AllPlayers.OfType<Player>().Where(p=>p!=null&&p.PlayerController!=null&&p.UserInfo!=null);}
  internal bool IsModded(Player p){return p!=null&&p.UserInfo!=null&&clients.ContainsKey(p.UserInfo.Identifier);}
  internal bool Eligible(Player p){return p!=null&&(!Settings.requireMod||IsModded(p));}
  // Only players near a spawned Shade are watched (every frame, so swings are read in time).
  void UpdateSeen(float now){
   bodies.Clear();foreach(var u in units.Values)if(u.Entity!=null)bodies.Add(u.Position);
   if(arenaFighter!=null&&arenaFighter.Entity!=null)bodies.Add(arenaFighter.Position);
   if(bodies.Count==0){if(seen.Count>0)seen.Clear();return;}
   live.Clear();
   foreach(var ip in Player.AllPlayers){
    var p=ip as Player;if(p==null||p.PlayerController==null||p.UserInfo==null)continue;
    var feet=p.PlayerController.PlayerFeetPosition;bool near=false;
    foreach(var b in bodies)if((feet-b).sqrMagnitude<40f*40f){near=true;break;}
    if(!near)continue;
    int id=p.UserInfo.Identifier;live.Add(id);ShadeSeen s;
    if(!seen.TryGetValue(id,out s)||s.Player!=p)seen[id]=s=new ShadeSeen{Player=p,C=p.PlayerController,Id=id,Name=p.UserInfo.Username};
    s.C=p.PlayerController;
    try{s.Update(now);}catch(Exception e){if(now>=nextSeen){nextSeen=now+30;Core.Warn("SHADE_SEE_FAILED "+e.Message);}}
   }
   drop.Clear();foreach(var id in seen.Keys)if(!live.Contains(id))drop.Add(id);
   foreach(var id in drop)seen.Remove(id);
  }
  internal IEnumerable<ShadeSeen> Seen {get{return seen.Values;}}
  internal ShadeSeen SeenOf(int id){ShadeSeen s;return seen.TryGetValue(id,out s)?s:null;}

  // ---------------------------------------------------------------- network
  internal void Register(Player player,string nonce){
   if(player==null||player.UserInfo==null||PlayerCommunicationManager.Instance==null)return;
   int id=player.UserInfo.Identifier;bool first=!clients.ContainsKey(id);
   Client c;if(!clients.TryGetValue(id,out c))clients[id]=c=new Client();
   c.Player=player;c.Seen=Time.unscaledTime;
   c.Arena=nonce!=null&&nonce.StartsWith(ArenaHall.Hello,StringComparison.OrdinalIgnoreCase);
   if(first)Core.Log("SHADE_CLIENT_READY player="+id+" name="+player.UserInfo.Username);
   PlayerCommunicationManager.Instance.SendMessageToPlayer(player,ShadeProtocol.ReadyPrefix+nonce,0f);
   foreach(var u in units.Values)u.RequestBroadcast();
   if(arenaFighter!=null)arenaFighter.RequestBroadcast();
  }
  internal void Receive(Player player,ShadeProtocol.Report report){
   if(player==null||player.UserInfo==null)return;Client c;
   if(!clients.TryGetValue(player.UserInfo.Identifier,out c))return;
   float now=Time.unscaledTime;if(now-c.WindowStart>1f){c.WindowStart=now;c.InWindow=0;}
   if(++c.InWindow>24)return;
   var u=BodyWithId(report.Id);
   if(u!=null)u.OnReport(player,report,now);
  }
  internal void Broadcast(string payload,Vector3 at){
   if(PlayerCommunicationManager.Instance==null)return;
   foreach(var c in clients.Values){
    var p=c.Player;if(p==null||p.PlayerController==null)continue;
    if((p.PlayerController.PlayerFeetPosition-at).sqrMagnitude>BroadcastRadius*BroadcastRadius)continue;
    try{PlayerCommunicationManager.Instance.SendMessageToPlayer(p,payload,0f);}catch{}
   }
  }

  // ---------------------------------------------------------------- commands
  const string NoPosts="Shade posts failed to load. Fix UserData/ShadeDuelist/posts.json, then: shade reload";
  internal string Place(Player p,int difficulty){
   EnsureLoaded();if(loadFailed)return NoPosts;
   var c=p.PlayerController;var post=new ShadePost{id=Settings.nextId++,difficulty=difficulty};
   post.Position=c.PlayerFeetPosition;
   var fwd=c.Head!=null?c.Head.forward:Vector3.forward;fwd.y=0;post.yaw=fwd.sqrMagnitude>.01f?ShadeMath.WrapYaw(ShadeMath.YawOf(fwd)):0;
   post.Clamp();Settings.posts.Add(post);units[post.id]=new ShadeUnit(this,post);MarkDirty();SaveNow();
   Core.Log("SHADE_PLACED post="+post.id+" at="+Fmt(post.Position)+" difficulty="+post.difficulty+" by="+p.UserInfo.Username);
   return "Placed Shade #"+post.id+" (difficulty "+post.difficulty+") at "+Fmt(post.Position)+", facing where "+p.UserInfo.Username+" looks. He rises when a player with the mod is near.";
  }
  internal string List(){
   EnsureLoaded();if(loadFailed)return NoPosts;if(units.Count==0)return "No Shades placed. Use: shade place <player> [difficulty 1-5]";
   var sb=new StringBuilder();sb.AppendLine(units.Count+" Shade post(s):");
   foreach(var u in units.Values.OrderBy(u=>u.Post.id))sb.AppendLine("  "+u.Describe());
   return sb.ToString();
  }
  internal string Remove(int id){
   EnsureLoaded();ShadeUnit u;if(!units.TryGetValue(id,out u))return "No Shade #"+id+".";
   u.Shutdown("removed");units.Remove(id);Settings.posts.RemoveAll(p=>p.id==id);MarkDirty();SaveNow();
   return "Removed Shade #"+id+".";
  }
  internal string Move(int id,Player p){
   EnsureLoaded();ShadeUnit u;if(!units.TryGetValue(id,out u))return "No Shade #"+id+".";
   var c=p.PlayerController;u.Post.Position=c.PlayerFeetPosition;
   var fwd=c.Head!=null?c.Head.forward:Vector3.forward;fwd.y=0;if(fwd.sqrMagnitude>.01f)u.Post.yaw=ShadeMath.WrapYaw(ShadeMath.YawOf(fwd));
   u.Shutdown("moved");MarkDirty();SaveNow();
   return "Moved Shade #"+id+" to "+Fmt(u.Post.Position)+".";
  }
  internal string Set(int id,string key,string value){
   EnsureLoaded();ShadeUnit u;if(!units.TryGetValue(id,out u))return "No Shade #"+id+".";
   var p=u.Post;key=(key??"").Trim().ToLowerInvariant();value=(value??"").Trim();float f;int i;
   switch(key){
    case "difficulty":if(!int.TryParse(value,NumberStyles.Integer,Inv,out i)||i<1||i>5)return "difficulty is 1 (novice) to 5 (master).";p.difficulty=i;break;
    case "health":if(!Num(value,out f)||f<.25f||f>5)return "health is a multiplier from 0.25 to 5.";p.health=f;break;
    case "damage":if(!Num(value,out f)||f<0||f>5)return "damage is a multiplier from 0 to 5.";p.damage=f;break;
    case "respawn":if(!Num(value,out f)||f<10||f>3600)return "respawn is 10 to 3600 seconds.";p.respawn=f;break;
    case "leash":if(!Num(value,out f)||f<4||f>40)return "leash is 4 to 40 metres.";p.leash=f;break;
    case "aggro":if(!Num(value,out f)||f<2||f>20)return "aggro is 2 to 20 metres.";p.aggro=f;break;
    case "mirror":{bool b;if(!Bool(value,out b))return "mirror is on or off.";p.mirror=b;break;}
    case "name":if(value.Length==0)return "Give a name.";p.name=value;break;
    case "enabled":{bool b;if(!Bool(value,out b))return "enabled is on or off.";p.enabled=b;break;}
    case "outfit":if(value!="challenger"&&value!="none")return "outfit is challenger (he wears his challenger's look) or none (ATT default). Use 'shade outfit <id> <player>' to save one.";p.outfit=value;break;
    default:return "Keys: difficulty, health, damage, respawn, leash, aggro, mirror, name, enabled, outfit.";
   }
   p.Clamp();u.Retune();MarkDirty();SaveNow();
   return "Shade #"+id+": "+key+" = "+Show(p,key);
  }
  internal string Outfit(int id,Player player){
   EnsureLoaded();ShadeUnit u;if(!units.TryGetValue(id,out u))return "No Shade #"+id+".";
   var o=ShadeOutfit.FromPlayer(player);if(o==null)return "Could not copy "+player.UserInfo.Username+"'s outfit.";
   u.Post.outfit="saved";u.Post.outfitBytes=o.Bytes;u.Post.outfitData=o.Data;u.Post.outfitFrom=player.UserInfo.Username;u.Redress();MarkDirty();SaveNow();
   return "Shade #"+id+" now wears "+player.UserInfo.Username+"'s outfit (as a shadow).";
  }
  internal string Gear(int id,Player player){
   EnsureLoaded();ShadeUnit u;if(!units.TryGetValue(id,out u))return "No Shade #"+id+".";
   string sword,shield,what;if(!ShadeGearServer.Capture(player,out sword,out shield,out what))return player.UserInfo.Username+" is not holding anything. Hold the weapon in your right hand and the shield in your left, then run it again.";
   if(sword!=null)u.Post.sword=sword;if(shield!=null)u.Post.shield=shield;u.Post.gearFrom=player.UserInfo.Username;
   u.GearChanged();MarkDirty();SaveNow();
   return "Shade #"+id+" now holds "+what+" (copied from "+player.UserInfo.Username+"; metals included).";
  }
  // Armor: copy what an online player wears (exact name or id), or a set by name, with an optional material.
  internal string Armor(int id,string what,string material){
   EnsureLoaded();ShadeUnit u;if(!units.TryGetValue(id,out u))return "No Shade #"+id+".";
   if(!ShadeArmorLink.CanDescribe)return ShadeArmorLink.Missing;
   var q=(what??"").Trim();if(q.Length==0)return "Name a player to copy, a set (metal, leather, woodland, hebios, forgeguard, flight suit, blight ripper...), a helmet (sallet, bucket...) or none.";
   string look,error;Player player=PlayerNamed(q);
   if(player==null&&q.Equals("default",StringComparison.OrdinalIgnoreCase)){
    u.Post.armor=ShadeGearServer.DefaultArmor;u.Post.armorFrom=null;u.GearChanged();MarkDirty();SaveNow();
    return "Shade #"+id+" wears his default armor again: "+ShadeArmorLink.Describe(u.ArmorLook)+" (the full Blight Ripper set).";
   }
   if(player!=null){
    if(!string.IsNullOrEmpty(material))return "Copying a player's armor keeps their metals; leave the material out.";
    if(!ShadeArmorLink.TryWorn(player.PlayerController,out look))return "Player Armor has no record of what "+player.UserInfo.Username+" wears yet (they may have just joined). Try again in a moment.";
    u.Post.armor=look;u.Post.armorFrom=player.UserInfo.Username;
   }else{
    string token;if(!ShadeGearServer.Material(material,out token,out error))return error;
    uint hash=0;if(token.Length>0)uint.TryParse(token,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out hash);
    if(!ShadeArmorLink.TrySet(q,hash,u.ArmorLook,out look,out error))return error??"That armor set could not be made.";
    u.Post.armor=look??"";u.Post.armorFrom=null;
   }
   u.GearChanged();MarkDirty();SaveNow();
   var described=ShadeArmorLink.Describe(u.ArmorLook);
   return string.IsNullOrEmpty(u.Post.armor)?"Shade #"+id+" no longer wears armor.":"Shade #"+id+" now wears "+described+(player!=null?" (copied from "+player.UserInfo.Username+", metals included)":"")+".";
  }
  static Player PlayerNamed(string q){
   int uid;bool byId=int.TryParse(q,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out uid);Player found=null;
   foreach(var ip in Player.AllPlayers){
    var p=ip as Player;if(p==null||p.UserInfo==null||p.PlayerController==null)continue;
    if(byId?p.UserInfo.Identifier==uid:string.Equals(p.UserInfo.Username,q,StringComparison.OrdinalIgnoreCase)){if(found!=null)return null;found=p;}
   }
   return found;
  }
  internal string Hold(int id,bool shieldHand,string item,string material,string look){
   EnsureLoaded();ShadeUnit u;if(!units.TryGetValue(id,out u))return "No Shade #"+id+".";
   string text;var q=(item??"").Trim();
   if(q.Equals("none",StringComparison.OrdinalIgnoreCase)||q.Equals("nothing",StringComparison.OrdinalIgnoreCase))text=GearSpec.None;
   else if(q.Equals("default",StringComparison.OrdinalIgnoreCase))text=shieldHand?ShadeGearServer.DefaultShield:ShadeGearServer.DefaultSword;
   else if(!shieldHand&&ShadeGearServer.IsLongsword(q)){
    string error,token,tint;
    if(!ShadeGearServer.Material(string.IsNullOrEmpty(material)?"darksteel":material,out token,out error))return error;
    if(!ShadeLooks.TryParse(look,out tint))return "Look is steel (the item's own), dark (dark steel) or shadow (spectral like him).";
    var g=ShadeGearServer.Longsword(token);g.Tint=tint;text=g.Encode();
   }
   else{
    string error,token,tint;var prefab=ShadeGearServer.Resolve(q,out error);if(prefab==null)return error;
    if(!ShadeGearServer.Material(material,out token,out error))return error;
    if(!ShadeLooks.TryParse(look,out tint))return "Look is steel (the item's own), dark (dark steel) or shadow (spectral like him).";
    text=GearSpec.Single(prefab.Hash,token,tint).Encode();
   }
   if(shieldHand)u.Post.shield=text;else u.Post.sword=text;u.Post.gearFrom=null;
   u.GearChanged();MarkDirty();SaveNow();
   return "Shade #"+id+" "+(shieldHand?"shield hand":"sword hand")+": "+ShadeGearServer.Describe(text)+".";
  }
  internal void SendGear(Player player,uint shadeId){
   if(player==null||player.UserInfo==null||PlayerCommunicationManager.Instance==null)return;Client c;
   if(!clients.TryGetValue(player.UserInfo.Identifier,out c))return;
   float now=Time.unscaledTime;if(now-c.WindowStart>1f){c.WindowStart=now;c.InWindow=0;}if(++c.InWindow>24)return;
   var u=BodyWithId(shadeId);if(u==null)return;
   try{PlayerCommunicationManager.Instance.SendMessageToPlayer(player,ShadeProtocol.GearPrefix+ShadeProtocol.EncodeGear(u.Id,u.GearHash,u.Post.sword,u.Post.shield,u.ArmorLook),0f);}catch(Exception e){Core.Warn("SHADE_GEAR_SEND_FAILED "+e.Message);}
  }
  internal string Respawn(string which){
   EnsureLoaded();int n=0;
   foreach(var u in units.Values){if(which=="all"||which==u.Post.id.ToString(Inv)){u.ForceRespawn();n++;}}
   return n==0?"No Shade matched \""+which+"\" (give an id or all).":"Respawned "+n+" Shade(s).";
  }
  internal string Enable(bool on){
   EnsureLoaded();Settings.enabled=on;MarkDirty();SaveNow();
   if(!on)foreach(var u in units.Values)u.Shutdown("disabled");
   return on?"Shades enabled.":"Shades disabled (bodies removed) until enabled.";
  }
  internal string RequireMod(bool on){EnsureLoaded();Settings.requireMod=on;MarkDirty();SaveNow();return on?"Only players running the ShadeDuelist client mod can wake and fight Shades.":"Any player can wake a Shade. Players without the client mod see a plain ghost and are never struck.";}
  internal bool Enabled {get{return Settings.enabled;}}
  internal string Reload(){
   foreach(var u in units.Values)u.Shutdown("reload");units.Clear();loaded=false;loadFailed=false;dirty=false;EnsureLoaded();
   return loadFailed?NoPosts:"Reloaded "+units.Count+" Shade post(s).";
  }
  internal string Status(){
   EnsureLoaded();var sb=new StringBuilder();
   sb.AppendLine("Shade Duelist "+Core.Version+(Settings.enabled?"":" (DISABLED)")+(loadFailed?" (posts.json FAILED TO LOAD)":""));
   sb.AppendLine("Posts: "+units.Count+", spawned: "+units.Values.Count(u=>u.Entity!=null)+", dueling: "+units.Values.Count(u=>u.Mode==ShadeMode.Duel));
   sb.AppendLine("Players with the client mod: "+clients.Count+(clients.Count>0?" ("+string.Join(", ",clients.Values.Where(c=>c.Player!=null&&c.Player.UserInfo!=null).Select(c=>c.Player.UserInfo.Username))+")":""));
   sb.Append("Require mod: "+(Settings.requireMod?"yes":"no")+", reference weapon damage: "+Settings.refDamage.ToString("0.##",Inv)+", file: "+store.FilePath);
   return sb.ToString();
  }
  internal string Ghosts(bool clear){return ShadeBodies.List(CurrentBodies(),clear);}
  internal string RefDamage(float value){EnsureLoaded();if(value<=0||value>1000)return "Give a positive number.";Settings.refDamage=value;MarkDirty();SaveNow();return "A native hit of "+value.ToString("0.##",Inv)+" damage now counts as one standard hit on a Shade.";}

  static bool Num(string s,out float f){return float.TryParse(s,NumberStyles.Float,Inv,out f)&&!float.IsNaN(f)&&!float.IsInfinity(f);}
  static bool Bool(string s,out bool b){s=s.ToLowerInvariant();b=s=="on"||s=="true"||s=="yes"||s=="1";return b||s=="off"||s=="false"||s=="no"||s=="0";}
  static string Show(ShadePost p,string key){
   switch(key){case "difficulty":return p.difficulty.ToString(Inv);case "health":return p.health.ToString("0.##",Inv);case "damage":return p.damage.ToString("0.##",Inv);
    case "respawn":return p.respawn.ToString("0",Inv)+" s";case "leash":return p.leash.ToString("0.#",Inv)+" m";case "aggro":return p.aggro.ToString("0.#",Inv)+" m";
    case "mirror":return p.mirror?"on":"off";case "name":return p.name;case "enabled":return p.enabled?"on":"off";case "outfit":return p.outfit;}
   return "?";
  }
  internal static string Fmt(Vector3 v){return "("+v.x.ToString("0.0",Inv)+", "+v.y.ToString("0.0",Inv)+", "+v.z.ToString("0.0",Inv)+")";}
 }
}
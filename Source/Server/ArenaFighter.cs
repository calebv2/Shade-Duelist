using System;
using Alta.Networking;
using UnityEngine;

namespace ShadeDuelistMod {
 public sealed partial class ShadeServer {
  // The arena owns exactly one temporary unit. Keep it out of units and
  // Settings.posts so that post IDs, saves, reloads and console commands
  // refer only to the owner's permanent Shades.
  ShadeUnit arenaFighter;
  internal int ArenaAppearance;
  internal bool HasAppearance(int id){
   EnsureLoaded();
   return id==0||units.ContainsKey(id);
  }
  internal bool ArenaActive => arenaFighter!=null;
  internal bool ArenaSpawned => arenaFighter!=null&&arenaFighter.Mode!=ShadeMode.Dead&&
   arenaFighter.Entity!=null&&!arenaFighter.Entity.IsBeingDestroyed&&arenaFighter.Id!=0;
  internal int ArenaVictor => arenaFighter==null?0:arenaFighter.ArenaKiller;
  internal bool ArenaStats(out int hpPct,out int hitsOnShade,out int hitsOnPlayer){
   var u=arenaFighter;hpPct=hitsOnShade=hitsOnPlayer=0;if(u==null)return false;
   hpPct=u.Mode==ShadeMode.Dead||u.ArenaKiller!=0?0:u.HealthPercent;hitsOnShade=u.FightHitsTaken;hitsOnPlayer=u.FightHitsLanded;return true;
  }

  internal bool ArenaCompatible(Player player){
   if(player==null||player.UserInfo==null||player.PlayerController==null)return false;
   Client client;
   return clients.TryGetValue(player.UserInfo.Identifier,out client)&&client.Player==player&&
    client.Arena&&Time.unscaledTime-client.Seen<=45f;
  }

  // Clients bind gate messages to the corresponding native network entity.
  internal void ArenaSend(string message){
   var manager=PlayerCommunicationManager.Instance;
   if(manager==null||string.IsNullOrEmpty(message))return;
   foreach(var c in clients.Values){
    if(!c.Arena||!ArenaCompatible(c.Player))continue;
    try{manager.SendMessageToPlayer(c.Player,message,0f);}
    catch(Exception e){Core.Warn("ARENA_SEND_FAILED "+e.Message);}
   }
  }

  internal void ArenaSendTo(Player player,string message){
   var manager=PlayerCommunicationManager.Instance;
   if(manager==null||string.IsNullOrEmpty(message)||!ArenaCompatible(player))return;
   try{manager.SendMessageToPlayer(player,message,0f);}catch(Exception e){Core.Warn("ARENA_SEND_FAILED "+e.Message);}
  }

  internal bool ArenaCreate(Player challenger,Vector3 center,float yaw,int difficulty){
   if(ArenaActive||!ArenaCompatible(challenger)||challenger.UserInfo.Identifier==0)return false;
   EnsureLoaded();
   if(!Enabled||loadFailed)return false;
   // Post 0 is reserved in memory. Saved posts always have positive IDs.
   var post=new ShadePost{id=0,Position=center,yaw=ShadeMath.WrapYaw(yaw),difficulty=difficulty,
    aggro=10f,leash=6f};
   // The optional reference supplies only the look, never a saved
   // position, health, respawn timer, difficulty or persistent identity.
   if(ArenaAppearance>0){
    ShadeUnit source;
    if(!units.TryGetValue(ArenaAppearance,out source))return false;
    var look=source.Post;
    post.sword=look.sword;post.shield=look.shield;post.armor=look.armor;
    post.outfit=look.outfit;post.outfitBytes=look.outfitBytes;
    post.outfitData=look.outfitData==null?null:(uint[])look.outfitData.Clone();
   }
   post.Clamp();
   arenaFighter=new ShadeUnit(this,post,challenger);
   return true; // The ordinary update loop spawns the body and publishes its state.
  }

  internal void ArenaUnlock(){
   if(arenaFighter!=null)arenaFighter.StartArenaDuel();
  }

  internal void ArenaEnd(){
   var unit=arenaFighter;
   arenaFighter=null;
   if(unit!=null)unit.EndArenaDuel();
  }
 }

 internal sealed partial class ShadeUnit {
  readonly Player contestant;
  readonly int contestantId;
  bool duelOpen;
  internal int ArenaKiller {get;private set;}
  // For the fight history: blows that counted against him, and his blows that hurt the challenger.
  internal int FightHitsTaken,FightHitsLanded;
  internal int HealthPercent {get{return maxHp<=0?0:UnityEngine.Mathf.Clamp(UnityEngine.Mathf.CeilToInt(100f*hp/maxHp),0,100);}}
  bool IsArena => contestantId!=0;

  internal ShadeUnit(ShadeServer owner,ShadePost post,Player challenger):this(owner,post){
   contestant=challenger;
   contestantId=challenger.UserInfo.Identifier;
  }
  internal void StartArenaDuel(){
   if(!IsArena||duelOpen||ArenaKiller!=0)return;
   duelOpen=true;
   nextAggro=0;
  }
  internal void EndArenaDuel(){
   duelOpen=false;
   Shutdown("arena ended");
  }
  // While a trial is open he never walks off to his post and resets: he holds the ring and keeps his wounds.
  float holdSince=-1;
  bool HoldsRing => IsArena&&duelOpen&&ArenaKiller==0;
  void HoldRing(float now){
   if(holdSince<0){
    holdSince=now;Hold(now);
    Core.Log("SHADE_HOLD post="+Post.id+" reason="+LostWhy()+" hp="+hp.ToString("0.#",Inv)+"/"+maxHp.ToString("0.#",Inv));
   }
   if(!MotionDone(now))return;
   var to=Post.Position-position;to.y=0;float d=to.magnitude;
   if(d>1.5f)Glide(now,to,Mathf.Min(d-1f,1.6f),1.8f,MotionEase.Smooth);
  }
  void Resume(){
   Core.Log("SHADE_RESUME post="+Post.id+" after="+(Time.unscaledTime-holdSince).ToString("0.#",Inv)+"s hp="+hp.ToString("0.#",Inv)+"/"+maxHp.ToString("0.#",Inv));
   holdSince=-1;
  }
  string LostWhy(){
   if(target==null)return "no target";
   if(!target.Alive)return "challenger down";
   return "challenger "+ShadeMath.FlatDistance(target.Feet,Post.Position).ToString("0.#",Inv)+" m from the post, "+
    ShadeMath.FlatDistance(target.Feet,position).ToString("0.#",Inv)+" m from him, height "+(target.Feet.y-position.y).ToString("0.#",Inv)+" m";
  }
  bool IsContestant(Player player){
   return player==contestant&&server.ArenaCompatible(player)&&player.UserInfo.Identifier==contestantId;
  }
  bool CanDuel(Player player){
   return !IsArena||(duelOpen&&ArenaKiller==0&&IsContestant(player));
  }
  Vector3 ArenaEndpoint(Vector3 point){
   // In particular, Dash normally permits an extra metre beyond a post.
   // All horizontal motion interpolates along a segment between endpoints.
   var delta=point-Post.Position;
   delta.y=0;
   if(delta.sqrMagnitude<=Post.leash*Post.leash)return point;
   var inside=Post.Position+delta.normalized*Post.leash;
   inside.y=point.y;
   return inside;
  }
 }
}
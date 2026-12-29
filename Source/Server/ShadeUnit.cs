using System;
using System.Collections.Generic;
using System.Globalization;
using Alta.Chunks;
using Alta.Impact;
using Alta.Intelligence;
using Alta.Networking;
using UnityEngine;

namespace ShadeDuelistMod {
 // One Shade, server side. He always exists at (or near) his post; his body
 // is spawned only while a player is near. Everything players see - where he
 // glides, which way he faces, which move he plays and when - comes from the
 // state this class publishes. ShadeBrain.cs holds his fighting decisions.
 internal sealed partial class ShadeUnit {
  const float SpawnRadius=70f,DespawnRadius=95f,DespawnDelay=15f;
  internal readonly ShadePost Post;readonly ShadeServer server;
  ShadeClone clone;NetworkEntity entity;
  internal NetworkEntity Entity {get{return entity;}}
  internal Vector3 Position {get{return position;}}
  internal uint Id {get{return clone!=null?clone.Identifier:0u;}}
  internal ShadeMode Mode {get{return mode;}}
  static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
  readonly System.Random rng;

  // 0.4.18: twice as hard at every level: half again the health and 1.35 times the damage, so beating him costs
  // a challenger about twice what it did. His timing is unchanged, so his blows can still be read.
  internal const float Tougher=1.5f,Harder=1.35f;
  struct Tuning {
   internal float Reaction,Gap,Feint,Parry,Dodge,Guard,Circle,Speed,Damage,Hits,Poise,GuardMax,Counter,Approach,Measure,Turn;internal int Combo;internal bool Steady;
   internal static Tuning For(int difficulty,float health){
    float k=(Mathf.Clamp(difficulty,1,5)-1)/4f;
    return new Tuning{Reaction=Mathf.Lerp(.32f,.12f,k),Gap=Mathf.Lerp(1.8f,.6f,k),Combo=1+Mathf.RoundToInt(3*k),Feint=.3f*k,Parry=Mathf.Lerp(.2f,.6f,k),Steady=k>=.5f,
     Dodge=Mathf.Lerp(.15f,.3f,k),Guard=Mathf.Lerp(.45f,.95f,k),Circle=Mathf.Lerp(1.1f,2.0f,k),Speed=Mathf.Lerp(.9f,1.25f,k),Damage=Mathf.Lerp(.8f,1.6f,k)*Harder,
     Hits=Mathf.Lerp(18,45,k)*Tougher*health,Poise=Mathf.Lerp(3.5f,7f,k),GuardMax=Mathf.Lerp(4,9,k),Counter=Mathf.Lerp(.15f,.6f,k),Approach=Mathf.Lerp(2.4f,3.4f,k),
     Measure=Mathf.Lerp(2.4f,2.1f,k),Turn=Mathf.Lerp(200,420,k)};
   }
  }
  Tuning T;

  // ---------------------------------------------------------------- state
  ShadeMode mode=ShadeMode.Dormant;float modeAt;
  Vector3 mFrom,mTo;float mAt,mDelay,mDur,mApex;MotionEase mEase;
  Vector3 position;float yaw;YawMode yawMode=YawMode.Fixed;float fixedYaw;bool yawLocked;
  MoveKind action;MoveDef def;float actionAt,actionSpeed=1;uint actionSeq;
  MoveKind prevAction;MoveDef prevDef;float prevAt,prevSpeed=1,prevEnded;uint prevSeq;
  uint eventSeq;ShadeEvent ev;Vector3 evAt;int evBy;
  uint seq;bool changed=true;float nextBroadcast;
  float hp,maxHp,poise,fatigue,lastHurtAt=-99;
  ShadeSeen target;float targetLostSince=-1;
  float respawnAt=-1,deadAt,farSince=-1,nextSpawnCheck,nextSync,nextAggro;
  readonly HashSet<long> resolved=new HashSet<long>();
  readonly Dictionary<int,float> lastStruckBy=new Dictionary<int,float>(),lastGearReport=new Dictionary<int,float>(),lastGearTouch=new Dictionary<int,float>();
  // Blows wait a moment before they count, so a blow that the client saw hit his shield or blade first is turned away.
  struct Strike {internal float At;internal int By;internal PlayerController C;internal float Raw;internal string Part;internal Vector3 Point;}
  readonly List<Strike> strikes=new List<Strike>();
  const float StrikeDelay=.14f,BlockWindow=.25f;
  // Whatever a challenger wears, at least this share of each blow gets through.
  const float ArmorFloor=.4f;
  static readonly DamageData PastArmor=new DamageData(DamageSource.Unknown);
  bool slammed;float steadyUntil;
  float lastParryStaggerAt=-99,lastFlinchAt=-99,lastBreakAt=-99,evTime=-99,carryHp=-1,carryUntil,nextSpawnTry;int spawnFailures;

  internal ShadeUnit(ShadeServer owner,ShadePost post){
   server=owner;Post=post;rng=new System.Random(post.id*7919+Environment.TickCount);
   Retune();Rest(Time.unscaledTime);
  }
  internal void Retune(){T=Tuning.For(Post.difficulty,Post.health);maxHp=T.Hits;if(hp<=0||hp>maxHp)hp=maxHp;changed=true;}
  internal void RequestBroadcast(){nextBroadcast=0;}
  float Rand(){return (float)rng.NextDouble();}

  // ---------------------------------------------------------------- motion
  Vector3 Sample(float now){return ShadeProtocol.SampleMotion(mFrom,mTo,now-mAt,mDelay,mDur,mEase,mApex);}
  bool MotionDone(float now){return now-mAt>=mDelay+mDur;}
  void MoveTo(float now,Vector3 to,float delay,float duration,MotionEase ease,float apex=0){
   if(IsArena)to=ArenaEndpoint(to);
   mFrom=Sample(now);mTo=to;mAt=now;mDelay=Mathf.Max(0,delay);mDur=Mathf.Max(0,duration);mEase=ease;mApex=apex;changed=true;
  }
  void Hold(float now){MoveTo(now,Sample(now),0,0,MotionEase.Linear);}
  void Place(float now,Vector3 at){mFrom=mTo=at;mAt=now;mDelay=mDur=0;mApex=0;mEase=MotionEase.Linear;position=at;changed=true;}
  // A straight glide that stays clear of walls, on the ground and inside the leash.
  bool Glide(float now,Vector3 dir,float distance,float speed,MotionEase ease,float delay=0){
   dir.y=0;if(dir.sqrMagnitude<1e-4f||distance<.05f)return false;dir.Normalize();
   var from=Sample(now);float clear=ShadeTerrain.Clear(from,from+dir*distance,.3f,.95f);
   float d=Mathf.Min(distance,clear-.2f);if(d<.12f)return false;
   var to=from+dir*d;var off=to-Post.Position;off.y=0;
   if(off.magnitude>Post.leash){var inside=Post.Position+off.normalized*Post.leash;inside.y=to.y;to=inside;d=ShadeMath.FlatDistance(from,to);if(d<.12f)return false;}
   float y;if(!ShadeTerrain.Ground(to,1.6f,3.2f,out y))return false;
   if(Mathf.Abs(y-from.y)>1.1f*d+.5f)return false;
   to.y=y;MoveTo(now,to,delay,d/Mathf.Max(.2f,speed),ease);return true;
  }

  // ---------------------------------------------------------------- actions and events
  float ActionTime(float now){return (now-actionAt)*actionSpeed;}
  bool Acting(float now){return def!=null&&ActionTime(now)<def.Length;}
  bool Attacking(float now){return Acting(now)&&def.Attack;}
  void Act(float now,MoveKind kind,float speed=-1){
   if(def!=null){prevAction=action;prevDef=def;prevAt=actionAt;prevSpeed=actionSpeed;prevEnded=now;prevSeq=actionSeq;
    // A blow cut short by a flinch, stagger, recoil or guard break can no longer land.
    if(kind==MoveKind.Flinch||kind==MoveKind.Stagger||kind==MoveKind.Recoil||kind==MoveKind.GuardBreak||kind==MoveKind.Death)prevDef=null;}
   if(++actionSeq==0)actionSeq=1;
   action=kind;def=ShadeMoves.Get(kind,IsArena);actionAt=now;actionSpeed=speed>0?speed:Speed;
   if(IsArena&&(kind==MoveKind.DashCut||kind==MoveKind.Riposte))actionSpeed=Mathf.Min(1.12f,actionSpeed);
   // The two gap closers keep a wind-up that can be read at any difficulty.
   if(kind==MoveKind.Lunge||kind==MoveKind.Rush)actionSpeed=Mathf.Min(1.12f,actionSpeed);
   if(def!=null&&(kind==MoveKind.Stagger||kind==MoveKind.GuardBreak))steadyUntil=now+def.Length/actionSpeed+2f;
   yawLocked=false;slammed=pounding=false;variant=0;changed=true;
   // Lunge and Rush set off along the line he faces when his facing locks, not the line from when he began (see Launch).
   launchPending=def!=null&&(kind==MoveKind.Lunge||kind==MoveKind.Rush);
   if(launchPending)Hold(now);
   else if(def!=null&&def.Lunge>0&&target!=null){
    var from=Sample(now);var dir=target.Feet-from;dir.y=0;float dist=dir.magnitude;
    if(dist<.01f)dir=Quaternion.Euler(0,yaw,0)*Vector3.forward;
    float lunge=Mathf.Clamp(Mathf.Min(def.Lunge,dist-.85f),0,def.Lunge);
    if(lunge>.05f)Glide(now,dir,lunge,lunge/Mathf.Max(.05f,(def.LungeTo-def.LungeFrom)/actionSpeed),MotionEase.Smooth,def.LungeFrom/actionSpeed);
    else Hold(now);
   }else if(def!=null&&(kind==MoveKind.Flinch||kind==MoveKind.Stagger||kind==MoveKind.GuardBreak||kind==MoveKind.Recoil||kind==MoveKind.Parry||kind==MoveKind.Taunt||kind==MoveKind.Burst))Hold(now);
  }
  void Event(ShadeEvent e,Vector3 at,int by){if(++eventSeq==0)eventSeq=1;ev=e;evAt=at;evBy=by;evTime=Time.unscaledTime;changed=true;}
  float Speed {get{return T.Speed*(Raging?1.08f:1f);}}
  bool Raging {get{return mode==ShadeMode.Duel&&hp<maxHp*.35f;}}

  // ---------------------------------------------------------------- lifecycle
  void SetMode(float now,ShadeMode next){if(mode==next)return;mode=next;modeAt=now;changed=true;}
  void Rest(float now){
   mode=ShadeMode.Dormant;modeAt=now;target=null;action=MoveKind.None;def=null;hp=maxHp;poise=fatigue=0;
   var at=Post.Position;Place(now,at);yaw=fixedYaw=Post.yaw;yawMode=YawMode.Fixed;resolved.Clear();strikes.Clear();
   ResetBrain();
  }
  internal void Shutdown(string why){Despawn(why);Rest(Time.unscaledTime);respawnAt=-1;}
  internal void ForceRespawn(){float now=Time.unscaledTime;Despawn("respawn command");Rest(now);respawnAt=-1;pendingRise=true;}
  bool pendingRise=true;
  internal void Redress(){if(clone!=null)clone.Dress(OutfitFor(target));}
  internal void GearChanged(){changed=true;Core.Log("SHADE_GEAR post="+Post.id+" sword="+ShadeGearServer.Describe(Post.sword)+" shield="+ShadeGearServer.Describe(Post.shield)+" armor="+ShadeArmorLink.Describe(ArmorLook));}
  ShadeOutfit OutfitFor(ShadeSeen challenger){
   if(Post.outfit=="saved"&&Post.outfitData!=null)return ShadeOutfit.Create(Post.outfitBytes,Post.outfitData)??ShadeOutfit.Default();
   if(Post.outfit=="challenger"&&challenger!=null)return ShadeOutfit.FromPlayer(challenger.Player);
   return null;
  }

  internal void Update(float now,float dt){
   if(!Post.enabled||!server.Enabled){if(entity!=null){Despawn("disabled");Rest(now);}return;}
   if(mode==ShadeMode.Dead&&entity!=null&&now-deadAt>3.4f)Despawn("fell");
   if(IsArena&&ArenaKiller!=0&&entity==null)return;
   if(!IsArena&&mode==ShadeMode.Dead&&entity==null&&now>=respawnAt){Rest(now);pendingRise=true;}
   UpdateBody(now);
   if(entity==null){if(mode!=ShadeMode.Dormant&&mode!=ShadeMode.Dead)Rest(now);return;}
   position=Sample(now);
   poise=Mathf.Max(0,poise-dt*.6f);fatigue=Mathf.Max(0,fatigue-dt*.25f);
   if(strikes.Count>0)ResolveStrikes(now);
   if(IsArena&&target!=null&&!CanDuel(target.Player))target=null;
   switch(mode){
    case ShadeMode.Dormant:if(now>=nextAggro){nextAggro=now+.25f;var t=FindChallenger(position,Post.aggro,true);if(t!=null)Wake(now,t);}break;
    case ShadeMode.Rising:
     if(!Acting(now)){var t=FindChallenger(position,Post.aggro,true);if(t!=null){target=t;StartDuel(now);}else{SetMode(now,ShadeMode.Dormant);action=MoveKind.None;def=null;yawMode=YawMode.Fixed;fixedYaw=Post.yaw;}}
     break;
    case ShadeMode.Alert:if(!Acting(now))StartDuel(now);break;
    case ShadeMode.Duel:Think(now,dt);if(now>=nextEngage){nextEngage=now+2f;Engage(target);}break;
    case ShadeMode.Return:Homeward(now);break;
    case ShadeMode.Dead:break;
   }
   if(Attacking(now)&&def.LockAt>=0&&ActionTime(now)>=def.LockAt)yawLocked=true;
   if(!Acting(now))yawLocked=false;
   UpdateYaw(now,dt);
   if(action==MoveKind.Leap&&!slammed&&Acting(now)&&ActionTime(now)>=1.05f){slammed=true;Slam(now);}
   if(action==MoveKind.Burst&&!slammed&&Acting(now)&&ActionTime(now)>=ShadeMoves.BurstAt){slammed=true;Burst();}
   if(clone!=null&&clone.Pin!=null)clone.Pin.Yaw=yaw;
   if(changed)Publish(now);else if(now>=nextBroadcast)Publish(now,false);
   if(now>=nextSync){nextSync=now+.5f;try{entity.ForcePositionSync();}catch(Exception e){Core.Warn("SHADE_SYNC_FAILED "+e.Message);}}
  }

  void UpdateYaw(float now,float dt){
   float want=yaw;
   switch(yawMode){
    case YawMode.FaceTarget:if(target!=null){var d=target.Feet-position;d.y=0;if(d.sqrMagnitude>.01f)want=ShadeMath.YawOf(d);}break;
    case YawMode.FaceMotion:{var m=mTo-mFrom;m.y=0;if(m.sqrMagnitude>.01f&&!MotionDone(now))want=ShadeMath.YawOf(m);break;}
    case YawMode.Fixed:want=fixedYaw;break;
   }
   if(mode==ShadeMode.Dead)return;
   float scale=ShadeMoves.TurnScale(Acting(now)?def:null,ActionTime(now),Mathf.DeltaAngle(yaw,want));if(scale<=0)return;
   float rate=T.Turn*scale*(mode==ShadeMode.Duel?1f:.6f);
   yaw=ShadeMath.WrapYaw(Mathf.MoveTowardsAngle(yaw,want,rate*dt));
  }

  void UpdateBody(float now){
   if(now<nextSpawnCheck)return;nextSpawnCheck=now+.5f;
   if(entity!=null&&(entity.IsBeingDestroyed||clone==null)){
    Core.Log("SHADE_BODY_LOST post="+Post.id+" destroyed="+entity.IsBeingDestroyed);
    // Lost mid-fight (chunk unload, another mod): he comes back with the health he had.
    bool fighting=mode==ShadeMode.Duel||mode==ShadeMode.Alert||mode==ShadeMode.Return;
    if(fighting&&hp<maxHp){carryHp=hp;carryUntil=now+60f;}
    entity=null;clone=null;if(mode!=ShadeMode.Dead)Rest(now);changed=true;
    nextSpawnTry=now+Mathf.Min(30f,2f*(1+spawnFailures++));
   }
   float nearest=float.PositiveInfinity;Player near=null;var at=entity!=null?position:Post.Position;
   foreach(var p in ShadeServer.Players()){
    if(IsArena&&!IsContestant(p))continue;
    if(!server.Eligible(p))continue;float d=Vector3.Distance(p.PlayerController.PlayerFeetPosition,at);if(d<nearest){nearest=d;near=p;}
   }
   if(entity==null){
    if(mode==ShadeMode.Dead||now<nextSpawnTry)return;
    if(near!=null&&nearest<=SpawnRadius)Spawn(near,now);
    return;
   }
   if(nearest>DespawnRadius){if(farSince<0)farSince=now;else if(now-farSince>DespawnDelay){Despawn("no players within "+DespawnRadius+"m");Rest(now);}}
   else farSince=-1;
  }
  void Spawn(Player near,float now){
   var at=Post.Position;Chunk chunk=null;
   try{chunk=LocationChunkHelper.GetBestContaining(at);}catch{}
   if(chunk==null)chunk=near.PositionChunk;if(chunk==null)return;
   NetworkEntity spawned=null;
   try{ShadeGhostPatch.Spawning=true;spawned=SpawnHelper.Spawn(ShadeProtocol.ClonePrefabHash,SpawnData.Default,chunk,at,Quaternion.Euler(0,Post.yaw,0),null);}
   catch(Exception e){Core.Warn("SHADE_SPAWN_FAILED post="+Post.id+" "+e.Message);}
   finally{ShadeGhostPatch.Spawning=false;}
   if(spawned==null){nextSpawnTry=now+Mathf.Min(60f,5f*(1+spawnFailures++));return;}spawned=spawned.PrefabRoot??spawned;
   var ghost=spawned.GetComponentInChildren<PlayerLikeSpectralGhost>(true);
   ShadeBodies.Track(spawned,ghost,Post.id);
   ShadeClone body=null;bool configured=false;
   try{body=spawned.gameObject.AddComponent<ShadeClone>();configured=body.Configure(this,ghost,spawned);}
   catch(Exception e){Core.Warn("SHADE_CONFIG_FAILED post="+Post.id+" "+e);}
   if(!configured){
    Core.Warn("SHADE_CONFIG_FAILED post="+Post.id+" ghost="+(ghost!=null)+" (retrying later)");
    try{if(body!=null)UnityEngine.Object.Destroy(body);if(!spawned.IsBeingDestroyed)spawned.SceneDestroy();}catch{}
    nextSpawnTry=now+Mathf.Min(120f,10f*(1+spawnFailures++));return;
   }
   spawnFailures=0;
   entity=spawned;clone=body;farSince=-1;nextSync=0;
   Rest(now);
   if(carryHp>0&&now<carryUntil)hp=Mathf.Clamp(carryHp,1f,maxHp);carryHp=-1;
   if(Post.outfit=="saved")clone.Dress(OutfitFor(null));
   if(pendingRise){pendingRise=false;SetMode(now,ShadeMode.Rising);Act(now,MoveKind.Rise,1f);yawMode=YawMode.Fixed;}
   Publish(now);
   Core.Log("SHADE_SPAWNED post="+Post.id+" id="+clone.Identifier+" at="+ShadeServer.Fmt(at)+" mode="+mode+" nearPlayer="+near.UserInfo.Identifier);
  }
  void Despawn(string reason){
   if(entity==null&&clone==null)return;
   uint id=Id;
   if(clone!=null)Core.Log("SHADE_DESPAWNED post="+Post.id+" id="+id+" reason="+reason);
   if(clone!=null)clone.Despawn();else if(entity!=null&&!entity.IsBeingDestroyed)entity.SceneDestroy();
   clone=null;entity=null;changed=true;
   if(id!=0)server.Broadcast(ShadeProtocol.GonePrefix+id.ToString(Inv),position);
  }

  // ---------------------------------------------------------------- publish
  void Publish(float now,bool bump=true){
   if(clone==null||clone.Identifier==0)return;
   if(bump){if(++seq==0)seq=1;}
   changed=false;nextBroadcast=now+.5f;
   var s=Snapshot(now);
   if(clone.Pin!=null)clone.Pin.SetState(s,0);
   server.Broadcast(ShadeProtocol.StatePrefix+ShadeProtocol.Encode(s),position);
  }
  ShadeState Snapshot(float now){
   var flags=ShadeFlags.None;if(Post.mirror)flags|=ShadeFlags.Mirror;if(Raging)flags|=ShadeFlags.Rage;
   return new ShadeState{Id=Id,Seq=seq,Post=Post.id,Mode=mode,Hp=(byte)Mathf.Clamp(Mathf.CeilToInt(100f*hp/Mathf.Max(.01f,maxHp)),0,100),
    Target=target!=null?target.Id:0,Flags=flags,From=mFrom,To=mTo,MotionElapsed=Mathf.Clamp(now-mAt,0,59f),MotionDelay=Mathf.Min(mDelay,59f),MotionDuration=Mathf.Min(mDur,59f),
    Ease=mEase,Apex=mApex,YawMode=yawMode,Yaw=yaw,ActionSeq=actionSeq,Action=def!=null?action:MoveKind.None,Variant=variant,ActionElapsed=Mathf.Clamp(now-actionAt,0,59f),ActionSpeed=Mathf.Clamp(actionSpeed,.1f,3.9f),
    EventSeq=eventSeq,Event=ev,EventAt=evAt,EventBy=evBy,Guard=(byte)Mathf.Clamp(Mathf.RoundToInt(T.Guard*100),0,100),Difficulty=(byte)Post.difficulty,Gear=GearHash};
  }
  internal uint GearHash {get{return GearSpec.Hash(Post.sword,Post.shield,ArmorLook);}}
  internal string ArmorLook {get{return ShadeGearServer.ArmorLook(Post.armor);}}
  internal string Describe(){
   return "#"+Post.id+" \""+Post.name+"\" at "+ShadeServer.Fmt(Post.Position)+" difficulty "+Post.difficulty+", "+mode+
    (entity!=null?" (spawned as "+Id+", health "+Mathf.CeilToInt(100f*hp/Mathf.Max(.01f,maxHp))+"%"+(target!=null?", fighting "+target.Name:"")+")":mode==ShadeMode.Dead?" (returns in "+Mathf.Max(0,Mathf.CeilToInt(respawnAt-Time.unscaledTime))+" s)":" (no player near)")+
    (Post.enabled?"":" DISABLED")+", health x"+Post.health.ToString("0.##",Inv)+", damage x"+Post.damage.ToString("0.##",Inv)+", respawn "+Post.respawn.ToString("0",Inv)+" s, leash "+Post.leash.ToString("0",Inv)+" m, aggro "+Post.aggro.ToString("0",Inv)+" m, mirror "+(Post.mirror?"on":"off")+", outfit "+Post.outfit+", sword "+ShadeGearServer.Describe(Post.sword)+", shield "+ShadeGearServer.Describe(Post.shield);
  }

  // ---------------------------------------------------------------- challengers
  ShadeSeen FindChallenger(Vector3 from,float radius,bool needSight){
   ShadeSeen best=null;float bestD=radius;
   foreach(var s in server.Seen){
    if(!s.Alive||!server.Eligible(s.Player)||!CanDuel(s.Player))continue;
    float d=ShadeMath.FlatDistance(s.Feet,from);if(d>bestD)continue;
    // Once an arena duel is on, its one contestant stays his opponent wherever they stand or climb in the hall.
    if(!(IsArena&&mode==ShadeMode.Duel)){
     if(Mathf.Abs(s.Feet.y-from.y)>3f)continue;
     if(ShadeMath.FlatDistance(s.Feet,Post.Position)>Post.leash+Mathf.Max(2f,Post.aggro*.5f))continue;
    }
    if(needSight&&!ShadeTerrain.Sight(from+Vector3.up*1.5f,s.Head))continue;
    best=s;bestD=d;
   }
   return best;
  }
  void Wake(float now,ShadeSeen who){
   target=who;targetLostSince=-1;Engage(who);
   Core.Log("SHADE_WAKE post="+Post.id+" by="+who.Id+" name="+who.Name);
   if(Post.outfit=="challenger"&&clone!=null)clone.Dress(OutfitFor(who));
   SetMode(now,ShadeMode.Alert);yawMode=YawMode.FaceTarget;Act(now,MoveKind.Awaken,1f);Hold(now);
  }
  void StartDuel(float now){
   SetMode(now,ShadeMode.Duel);yawMode=YawMode.FaceTarget;action=MoveKind.None;def=null;ResetBrain();
   nextAttackAt=now+Mathf.Lerp(.6f,1.4f,Rand());nextStep=now;comboLeft=0;changed=true;
  }
  void GoHome(float now,string why){
   Core.Log("SHADE_RETURN post="+Post.id+" reason="+why);
   target=null;SetMode(now,ShadeMode.Return);yawMode=YawMode.FaceMotion;Hold(now);
  }
  void Homeward(float now){
   if(now>=nextAggro){nextAggro=now+.3f;var t=FindChallenger(position,Post.aggro,true);if(t!=null){target=t;StartDuel(now);return;}}
   if(!MotionDone(now))return;
   var to=Post.Position-position;to.y=0;float d=to.magnitude;
   if(d<.35f){Rest(now);hp=maxHp;Core.Log("SHADE_HOME post="+Post.id);return;}
   if(!Glide(now,to,Mathf.Min(d,2.4f),2.2f,MotionEase.Linear)){
    // Blocked: slip straight home (a ghost can pass through).
    Place(now,Post.Position);Rest(now);
   }
  }

  // ---------------------------------------------------------------- being hit
  // Arrows and anything else thrown or shot (a weapon nobody is holding when it lands). He turns nearly
  // all of them on his shield: only one that catches him reeling, or the odd one from behind, gets through.
  internal static float ArrowBlock(bool front,bool guarding,bool reeling){return reeling?0f:front?(guarding?.95f:.75f):.4f;}
  static bool Loosed(ImpactHit hit){
   var t=hit as ImpactHitWithTool;if(t==null||t.Tool==null)return false;
   try{var p=t.Tool.Pickup;return p!=null&&p.Interactors.Count==0;}catch{return false;}
  }
  bool TurnArrow(float now,int by,PlayerController pc,ImpactHit hit){
   if(mode!=ShadeMode.Duel)return false;   // asleep or saluting: handled like any other early blow
   var to=pc.PlayerFeetPosition-position;to.y=0;
   bool front=to.sqrMagnitude<1e-4f||Vector3.Angle(Quaternion.Euler(0,yaw,0)*Vector3.forward,to)<100f;
   bool reeling=Acting(now)&&(action==MoveKind.Stagger||action==MoveKind.GuardBreak);
   float chance=ArrowBlock(front,GuardUp(now),reeling);
   if(Rand()>=chance)return false;
   Event(ShadeEvent.ShieldStruck,hit.Point,by);
   Core.Log("SHADE_ARROW_BLOCKED post="+Post.id+" by="+by+" chance="+chance.ToString("0.##",Inv)+(front?"":" (from behind)"));
   return true;
  }
  bool Intangible(float now){
   if(mode==ShadeMode.Dead||mode==ShadeMode.Rising)return true;
   if(!Acting(now))return false;float t=ActionTime(now);
   switch(action){
    case MoveKind.Backstep:case MoveKind.Sidestep:return t<.34f;
    case MoveKind.DashCut:
     // Use the same speed-scaled interval as the replicated dash motion.
     if(IsArena)return mEase==MotionEase.Dash&&now-mAt>=mDelay&&!MotionDone(now);
     return t>.26f&&t<.62f;
    case MoveKind.Leap:return ShadeProtocol.InLeap(new ShadeState{Ease=mEase,MotionDelay=mDelay,MotionDuration=mDur},now-mAt);
   }
   return false;
  }
  internal void OnStruck(ImpactHit hit){
   float now=Time.unscaledTime;
   var pc=hit.PlayerWielder;if(pc==null||pc.NetworkPlayer==null||pc.NetworkPlayer.UserInfo==null)return;
   var player=pc.NetworkPlayer;int by=player.UserInfo.Identifier;
   if(!CanDuel(player))return;
   if(!server.Eligible(player)){Core.Log("SHADE_STRUCK_IGNORED post="+Post.id+" by="+by+" (no client mod)");return;}
   // Glancing touches the game itself would not count, and blows from out of reach.
   if(!hit.IsValid||hit.HealthDamage<=0)return;
   if(Loosed(hit)){if(Intangible(now)||TurnArrow(now,by,pc,hit))return;}
   else if(ShadeMath.FlatDistance(pc.PlayerFeetPosition,position)>5f)return;
   if(Intangible(now))return;
   float last;if(lastStruckBy.TryGetValue(by,out last)&&now-last<.4f)return;lastStruckBy[by]=now;
   strikes.Add(new Strike{At=now,By=by,C=pc,Raw=hit.HealthDamage,Part=hit.ImpactDetector!=null?hit.ImpactDetector.name:"",Point=hit.Point});
  }
  // In a duel his guard is only up while he is free to use it: not while he attacks or recovers from
  // an attack, and not while he is staggered, guard-broken, knocked back off a block, or taunting.
  bool GuardUp(float now){return Guards(mode,Acting(now),action);}
  internal static bool Guards(ShadeMode mode,bool acting,MoveKind action){
   if(mode!=ShadeMode.Duel||!acting)return true;
   return action==MoveKind.Parry||action==MoveKind.Backstep||action==MoveKind.Sidestep||action==MoveKind.Flinch;
  }
  // How much of his health one clean hit takes. Square root: a strong weapon still counts for more,
  // but an ordinary clean hit is close to one standard hit (he has Tuning.Hits of those).
  // The cap keeps the heaviest weapons near the same fight length (about 18 clean hits at difficulty 3).
  internal static float StrikeWeight(float raw,float reference){return Mathf.Clamp(Mathf.Sqrt(Mathf.Max(0,raw)/Mathf.Max(.01f,reference)),.25f,1.2f);}
  // A hit counts in full only with a real swing's time behind it. Hits from one challenger that come
  // faster than FlurryGap apart count for proportionally less (half at the 0.4 s minimum), so flailing
  // takes his health no faster than swinging properly.
  internal const float FlurryGap=.8f;
  internal static float FlurryFactor(float gap){return Mathf.Clamp(gap/FlurryGap,.5f,1f);}
  readonly Dictionary<int,float> lastCounted=new Dictionary<int,float>();
  internal static float HitsAt(int difficulty){return Tuning.For(difficulty,1f).Hits;}
  // Health still to remove after a blow of dmg only took lost (0 = the blow did enough, or nothing at all).
  internal static float PastArmorNeed(float dmg,float lost){float floor=dmg*ArmorFloor;return lost>dmg*.01f&&lost<floor-.004f?floor-lost:0f;}
  void ResolveStrikes(float now){
   for(int i=0;i<strikes.Count;){
    var s=strikes[i];if(now-s.At<StrikeDelay){i++;continue;}
    strikes.RemoveAt(i);
    float touch;
    if(lastGearTouch.TryGetValue(s.By,out touch)&&Mathf.Abs(touch-s.At)<BlockWindow){Core.Log("SHADE_STRUCK_GUARDED post="+Post.id+" by="+s.By+" (hit his shield or blade first)");continue;}
    if(mode==ShadeMode.Dead||entity==null||s.C==null||(IsArena&&!CanDuel(s.C.NetworkPlayer)))continue;
    ApplyStrike(now,s);
   }
  }
  void ApplyStrike(float now,Strike s){
   int by=s.By;var pc=s.C;string part=s.Part;
   float partMul=part.IndexOf("Head",StringComparison.OrdinalIgnoreCase)>=0?1.5f:(part.IndexOf("wrist",StringComparison.OrdinalIgnoreCase)>=0||part.IndexOf("elbow",StringComparison.OrdinalIgnoreCase)>=0)?.7f:1f;
   float raw=s.Raw;
   // Not fighting yet (asleep, or still in his waking salute): a blow wakes him but costs him nothing.
   if(mode==ShadeMode.Dormant||mode==ShadeMode.Alert){
    Core.Log("SHADE_STRUCK_EARLY post="+Post.id+" by="+by+" (not fighting yet, no health lost)");
    var early=server.SeenOf(by);
    if(early!=null){if(mode==ShadeMode.Dormant)Wake(now,early);else target=early;}
    return;
   }
   float prev;float flurry=lastCounted.TryGetValue(by,out prev)?FlurryFactor(now-prev):1f;lastCounted[by]=now;
   float weight=StrikeWeight(raw,server.Settings.refDamage)*partMul*flurry;
   hp-=weight;lastHurtAt=now;swings.Enqueue(now);FightHitsTaken++;
   // Poise builds from clean hits, but not while he is already reeling or just after (no stagger chains).
   if(now>=steadyUntil)poise+=weight*.6f;
   Event(ShadeEvent.Hurt,s.Point,by);
   float fromD=pc!=null?ShadeMath.FlatDistance(pc.PlayerFeetPosition,position):0f;var reachOf=server.SeenOf(by);
   Core.Log("SHADE_STRUCK post="+Post.id+" by="+by+" dist="+fromD.ToString("0.0",Inv)+(reachOf!=null&&reachOf.Armed?" reach="+reachOf.Reach.ToString("0.0",Inv):"")+" raw="+raw.ToString("0.##",Inv)+" weight="+weight.ToString("0.##",Inv)+(flurry<1f?" flurry="+flurry.ToString("0.##",Inv):"")+" part="+part+" hp="+hp.ToString("0.#",Inv)+"/"+maxHp.ToString("0.#",Inv));
   var seenBy=server.SeenOf(by);Engage(seenBy);
   if(mode!=ShadeMode.Duel){if(seenBy!=null){if(mode==ShadeMode.Dormant||mode==ShadeMode.Return)Wake(now,seenBy);else target=seenBy;}}
   else if(seenBy!=null&&(target==null||Rand()<.35f))target=seenBy;
   if(hp<=0){Die(now,by);return;}
   StruckFromRange(now,fromD);
   if(Acting(now)&&def.Armored(ActionTime(now)))return;
   if(mode==ShadeMode.Alert)return;
   bool reeling=Acting(now)&&(action==MoveKind.Stagger||action==MoveKind.Flinch||action==MoveKind.GuardBreak);
   if(reeling)return;
   if(poise>=T.Poise){poise=0;lastFlinchAt=now;Act(now,MoveKind.Stagger);Event(ShadeEvent.Stagger,s.Point,by);comboLeft=0;nextAttackAt=now+1.2f/Speed+.3f;return;}
   // From difficulty 3 a single blow no longer stops an attack he has started (only a stagger does).
   if(!Attacking(now)||(!T.Steady&&ActionTime(now)<def.LiveFrom)){
    // A poke from out of his reach does not make him flinch: he answers it instead (StruckFromRange).
    if(fromD>=2.2f&&queued!=MoveKind.None&&!Acting(now))return;
    // He flinches at most about once every two seconds; between flinches he answers a pestering blade.
    if(now-lastFlinchAt<1.8f){if(!Acting(now)&&punishAt<0&&Rand()<Mathf.Max(.5f,T.Counter))punishAt=now+.12f;return;}
    lastFlinchAt=now;Act(now,MoveKind.Flinch);comboLeft=0;
    punishAt=Rand()<T.Counter?now+.32f:-1;nextAttackAt=Mathf.Max(nextAttackAt,now+.5f);
   }
  }
  void Die(float now,int by){
   if(IsArena){
    if(!duelOpen||by!=contestantId||ArenaKiller!=0)return;
    ArenaKiller=by;
   }
   Core.Log("SHADE_DEFEATED post="+Post.id+" by="+by);
   SetMode(now,ShadeMode.Dead);deadAt=now;respawnAt=now+Post.respawn;Act(now,MoveKind.Death,1f);Hold(now);yawLocked=true;
   Event(ShadeEvent.Kill,position+Vector3.up*1.2f,by);
  }

  // ---------------------------------------------------------------- client reports
  bool InWindow(uint aSeq,float now,out MoveDef d,out float t){
   d=null;t=0;
   if(aSeq==actionSeq&&def!=null){d=def;t=ActionTime(now);}
   else if(aSeq==prevSeq&&prevDef!=null&&now-prevEnded<.6f){d=prevDef;t=(now-prevAt)*prevSpeed;}
   if(d==null||!d.Attack)return false;
   return t>=d.LiveFrom-.2f&&t<=d.LiveTo+.65f;
  }
  internal void OnReport(Player player,ShadeProtocol.Report r,float now){
   if(entity==null||mode==ShadeMode.Dead||!CanDuel(player))return;
   var c=player.PlayerController;if(c==null)return;int by=player.UserInfo.Identifier;
   float reach=(action==MoveKind.Leap||action==MoveKind.DashCut||action==MoveKind.Lunge||action==MoveKind.Rush)?6.5f:4.3f;
   if(ShadeMath.FlatDistance(c.PlayerFeetPosition,position)>reach+1.5f||Mathf.Abs(c.PlayerFeetPosition.y-position.y)>3.5f)return;
   var at=r.At;if((at-position).sqrMagnitude>9f*9f)at=c.PlayerFeetPosition+Vector3.up*1.2f;
   switch(r.Kind){
    case ShadeProtocol.ReportKind.HitMe:{
     MoveDef d;float t;if(!InWindow(r.ActionSeq,now,out d,out t))return;
     if(ShadeMath.FlatDistance(c.PlayerFeetPosition,position)>reach)return;
     long key=((long)r.ActionSeq<<32)|(uint)by;if(!resolved.Add(key))return;Trim();
     // 3 = the blow beat a weapon that was only held up (or was too heavy for a weapon to stop).
     float part=r.Value>=2.5f?.6f:r.Value>=1.5f?.5f:r.Value>=.5f?1.25f:1f;
     Event(ShadeEvent.Struck,at,by);
     HurtPlayer(c,d.Damage*4.5f*part,d.Hit,at,"blade "+d.Kind);
     break;}
    case ShadeProtocol.ReportKind.ShieldBlocked:
    case ShadeProtocol.ReportKind.WeaponParried:{
     MoveDef d;float t;if(!InWindow(r.ActionSeq,now,out d,out t))return;
     long key=((long)r.ActionSeq<<32)|(uint)by;if(!resolved.Add(key))return;Trim();
     bool parried=r.Kind==ShadeProtocol.ReportKind.WeaponParried;
     float swing=r.Value;var parrier=server.SeenOf(by);if(parrier!=null)swing=Mathf.Min(swing,parrier.TipSpeed*1.5f+.8f);
     // A weapon only turns a light blow, and only when it was swung into his blade (see ShadeMoves.ParrySpeed).
     if(parried&&(ShadeMoves.Heavy(d)||swing<ShadeMoves.ParrySpeed*.8f)){
      if(ShadeMath.FlatDistance(c.PlayerFeetPosition,position)>reach)return;
      Event(ShadeEvent.Struck,at,by);HurtPlayer(c,d.Damage*4.5f*.6f,d.Hit,at,"blade "+d.Kind+" through a weapon guard");
      break;
     }
     var shielded=ShieldResult.Held;
     if(parried)Event(ShadeEvent.Parried,at,by);
     else{
      if(ShadeMath.FlatDistance(c.PlayerFeetPosition,position)>reach)return;
      shielded=BlockedByShield(now,by,c,d,at);
     }
     blockedTimes++;
     if(r.ActionSeq==actionSeq&&Acting(now)&&!def.Armored(ActionTime(now))){
      if(parried&&swing>4.5f&&now-lastParryStaggerAt>5f){lastParryStaggerAt=now;Act(now,MoveKind.Stagger);Event(ShadeEvent.Stagger,at,by);comboLeft=0;nextAttackAt=now+1.4f;}
      else{Act(now,MoveKind.Recoil);comboLeft=Rand()<T.Counter*.5f?1:0;nextAttackAt=now+(shielded==ShieldResult.Held?.55f:.2f)/Speed;}
     }
     // Through a broken guard he follows up as soon as his blade is back.
     if(shielded==ShieldResult.Broken){queued=MoveKind.Riposte;punishAt=now+.25f;}
     break;}
    case ShadeProtocol.ReportKind.StruckShield:
    case ShadeProtocol.ReportKind.StruckSword:{
     // His shield and blade only turn a blow while he is guarding (see GuardUp).
     if(GuardUp(now))lastGearTouch[by]=now;
     float last;if(lastGearReport.TryGetValue(by,out last)&&now-last<.3f)return;lastGearReport[by]=now;
     bool shield=r.Kind==ShadeProtocol.ReportKind.StruckShield;
     Event(shield?ShadeEvent.ShieldStruck:ShadeEvent.Clash,at,by);
     var seenBy=server.SeenOf(by);if(mode!=ShadeMode.Duel&&seenBy!=null&&server.Eligible(player)){if(mode==ShadeMode.Dormant||mode==ShadeMode.Return)Wake(now,seenBy);return;}
     if(mode!=ShadeMode.Duel)return;
     if(shield){
      bool guarding=!Acting(now)||action==MoveKind.Parry;
      if(!guarding||now-lastBreakAt<3.5f)break;
      fatigue+=Mathf.Clamp(r.Value/4f,.3f,1.6f);
      if(fatigue>=T.GuardMax){fatigue=0;lastBreakAt=now;Act(now,MoveKind.GuardBreak);Event(ShadeEvent.GuardBreak,at,by);comboLeft=0;nextAttackAt=now+1.5f;return;}
      if(!Acting(now)&&Rand()<T.Counter)punishAt=now+.12f;
     }else{
      if(action==MoveKind.Parry&&Acting(now)){parrySucceeded=true;Event(ShadeEvent.Parried,at,by);}
      else if(!Acting(now)&&Rand()<T.Counter*.6f)punishAt=now+.1f;
     }
     break;}
   }
  }
  void Trim(){if(resolved.Count>512)resolved.Clear();}

  // The game's own "in combat" state. His blows are not tool hits, so the game never started it by itself:
  // this pops the player's combat shield and keeps it down while the duel lasts.
  float nextEngage;bool engageWarned;
  void Engage(PlayerController c,float dmg){
   if(c==null)return;
   try{c.OnCausedCombat(entity,(c.PlayerFeetPosition-position).sqrMagnitude,dmg);}
   catch(Exception e){if(!engageWarned){engageWarned=true;Core.Warn("SHADE_COMBAT_FAILED "+e.Message);}}
  }
  void Engage(ShadeSeen s){if(s==null||s.C==null||!s.Alive||(IsArena&&!CanDuel(s.Player)))return;Engage(s.C,0f);}

  internal static float CrippleRatio(HitKind kind)=>kind==HitKind.Blunt?1.5f:1f;
  void HurtPlayer(PlayerController c,float percent,HitKind kind,Vector3 at,string what){
   if(IsArena&&(c==null||!CanDuel(c.NetworkPlayer)))return;
   var h=c.Health;if(h==null||h.Health<=0||Post.damage<=0)return;
   float dmg=percent/100f*h.MaxHealth*T.Damage*Post.damage;if(dmg<=0)return;
   var dir=c.PlayerFeetPosition-position;dir.y=0;dir=dir.sqrMagnitude>1e-4f?dir.normalized:Vector3.forward;
   var type=kind==HitKind.Pierce?ImpactType.Pierce:kind==HitKind.Blunt?ImpactType.Blunt:ImpactType.Slash;
   float before=h.Health,topUp=0;
   // Slows like the game's own mobs: cripple at least equal to the damage (Wyrm 1:1), blunt blows
   // (shield bash, slam) half again more like a Turabada's. The game turns cripple into a slower walk.
   float cr=CrippleRatio(kind);
   try{
    h.DetectImpact(new ImpactHit(dmg,dmg*cr,1f,1f,null,type,at,-dir,dir,null,entity,null));
    // Armor (and anything else that soaks a blow) may stop at most 60% of it. A blow that did nothing
    // at all (god mode, spawn protection, another mod handling the damage) is left alone.
    float lost=before-h.Health,need=PastArmorNeed(dmg,lost);
    if(h.Health>0&&need>0){
     float mid=h.Health;
     if(need>=mid-.01f)h.DetectImpact(new ImpactHit(dmg*need/lost,dmg*need/lost*cr,1f,1f,null,type,at,-dir,dir,null,entity,null));   // lethal: stays an ordinary blow of his
     else{
      h.ReceiveDamage(need,need*cr,PastArmor);
      float got=mid-h.Health;
      if(h.Health>0&&got>need*.05f&&got<need*.9f)h.ReceiveDamage((need-got)*need/got,0f,PastArmor);
     }
     topUp=before-h.Health-lost;
    }
   }
   catch(Exception e){Core.Warn("SHADE_HIT_PLAYER_FAILED "+e.Message);return;}
   if(before-h.Health>0)FightHitsLanded++;
   if(h.Health>0)Engage(c,dmg);
   Core.Log("SHADE_HIT_PLAYER post="+Post.id+" player="+(c.NetworkPlayer!=null&&c.NetworkPlayer.UserInfo!=null?c.NetworkPlayer.UserInfo.Identifier:0)+" by="+what+" dmg="+dmg.ToString("0.##",Inv)+" hp="+before.ToString("0.##",Inv)+"->"+h.Health.ToString("0.##",Inv)+"/"+h.MaxHealth.ToString("0",Inv)+(topUp>0?" pastArmor="+topUp.ToString("0.##",Inv):""));
   if(h.Health<=0&&before>0)OnKilled(c);
  }
  void Burst(){
   var at=position;Event(ShadeEvent.Burst,at,target!=null?target.Id:0);
   foreach(var s in server.Seen){
    if(!s.Alive||!server.IsModded(s.Player)||!CanDuel(s.Player))continue;
    float d=ShadeMath.FlatDistance(s.Feet,at);if(d>ShadeMoves.BurstRadius||Mathf.Abs(s.Feet.y-at.y)>2f)continue;
    long key=((long)actionSeq<<32)|(uint)s.Id;if(resolved.Contains(key))continue;resolved.Add(key);
    HurtPlayer(s.C,ShadeMoves.BurstHurt(d),HitKind.Blunt,s.Feet+Vector3.up*.9f,"energy burst");
   }
  }
  void Slam(float now){
   if(pounding){PoundLands();return;}
   var at=position;Event(ShadeEvent.Slam,at,0);
   foreach(var s in server.Seen){
    if(!s.Alive||!server.IsModded(s.Player)||!CanDuel(s.Player))continue;
    float d=ShadeMath.FlatDistance(s.Feet,at);if(d>2.8f||Mathf.Abs(s.Feet.y-at.y)>1.2f)continue;
    long key=((long)actionSeq<<32)|(uint)s.Id;if(resolved.Contains(key))continue;resolved.Add(key);
    HurtPlayer(s.C,8f*(1-.4f*d/2.8f),HitKind.Blunt,s.Feet+Vector3.up*.3f,"shockwave");
   }
  }
 }
}
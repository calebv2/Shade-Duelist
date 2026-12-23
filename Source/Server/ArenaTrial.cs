using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Alta.Networking;
using Alta.Chunks;
using Hearthring;
using Newtonsoft.Json;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ShadeDuelistMod
{
    internal sealed class ArenaTrial
    {
        sealed class Location
        {
            // The ATT world save is the only placement owner. Legacy JSON
            // positions are deliberately ignored to avoid a second copy.
            public int difficulty=3;
            public int appearance;

        }
        readonly ShadeServer server;
        readonly ArenaLoss loss=new ArenaLoss();
        readonly ArenaRewards loot=new ArenaRewards();
        readonly Dictionary<Transform,Player> bodies=new Dictionary<Transform,Player>();
        readonly Dictionary<Player,Transform> feet=new Dictionary<Player,Transform>();
        readonly List<Player> stale=new List<Player>();
        readonly string locationFile=Path.Combine(ShadeFiles.Folder,"hearthring.json");
        readonly string winsFile=Path.Combine(ShadeFiles.Folder,"hearthring-wins.json");
        TrialLedger wins;
        Location place;
        ArenaHall hall;
        ArenaAnchor anchor;
        Vector3 center;
        Quaternion facing;
        float settle;
        ArenaController G=>hall.Gates;
        Player duelist;
        int account;
        bool loaded,engaged,losing,recorded,awarded,dirty,collecting;
        // A player still on their 7-day wait may fight again as practice: same duel, no chests, no new wait.
        bool practice;
        // The level whose chests this trial hands out: the fight's level, or an owed one when collecting.
        int rewardLevel;
        // Difficulty board (0.4.9): each player's own pick (account -> level), kept while the server runs.
        // The fight takes the challenger's pick when the airlock seals; nobody else's touch changes it.
        readonly Dictionary<int,int> picks=new Dictionary<int,int>(),shown=new Dictionary<int,int>();
        readonly Dictionary<int,KeyValuePair<int,float>> touching=new Dictionary<int,KeyValuePair<int,float>>();
        readonly HashSet<int> near=new HashSet<int>();
        internal const float TouchHold=.25f;
        int level=ArenaLevels.Default;
        float lastWarn,nextState,lastTip,nextTry,spawnBy,saveAt,retryAt,wonAt,faultSince;
        string lastGate,problem;
        internal ArenaTrial(ShadeServer server){this.server=server;}

        void EnsureLoaded()
        {
            if(loaded){RefreshBinding();return;}
            if(wins==null){wins=new TrialLedger(winsFile);if(wins.ArchivedTo!=null)Core.Log("ARENA_WINS_RESET per-level loot waits: every player starts fresh; old winner file kept as "+wins.ArchivedTo);ArenaLeaderboard.Refresh();}
            place=File.Exists(locationFile)?JsonConvert.DeserializeObject<Location>(File.ReadAllText(locationFile)):new Location();
            if(place==null||place.difficulty<1||place.difficulty>5)throw new InvalidDataException("Invalid hearthring.json");
            loaded=true;
            RefreshBinding();
        }
        void RefreshBinding()
        {
            if(hall!=null&&(!anchor||!anchor.Usable))Detach();
            foreach(var candidate in ArenaPrefab.Loaded)
            {
                if(!candidate||!candidate.Usable)continue;
                if(hall==null)Attach(candidate);
                else if(anchor!=candidate)candidate.Hall.Gates.outer.Pose(0);
            }
            if(hall!=null)FollowBuilding();
        }
        void Detach()
        {
            if(hall==null)return;
            if(hall.Gates)
            {
                G.onAirlockSealed.RemoveListener(Seal);
                G.onAdmissionCancelled.RemoveListener(Release);
                G.onFightStarted.RemoveListener(Engage);
                G.onArenaReset.RemoveListener(Release);
                G.canEnter=null;G.opponentReady=null;
                G.ResetArena();
            }
            Release();
            foreach(var feetProxy in feet.Values)if(feetProxy)Object.Destroy(feetProxy.gameObject);
            feet.Clear();bodies.Clear();stale.Clear();
            anchor=null;hall=null;lastGate=null;nextState=0;
            server.ArenaSend(ArenaHall.Prefix+"off");
        }
        static Quaternion Upright(Quaternion q)=>Quaternion.Euler(0,q.eulerAngles.y,0);
        // Quaternion.Angle can report a small angle even for the same pose
        // round-tripped through Euler angles. That must not keep resetting the airlock.
        static bool Changed(Quaternion a,Quaternion b)
        {
            var d=Quaternion.Inverse(a)*b;
            return d.x*d.x+d.y*d.y+d.z*d.z>1e-8f;
        }
        void FollowBuilding()
        {
            var t=anchor.transform;
            bool moved=(t.position-center).sqrMagnitude>1e-8f||Changed(t.rotation,facing);
            bool resized=(t.localScale-Vector3.one).sqrMagnitude>1e-8f;
            if(!moved&&!resized)return;
            var yaw=Upright(t.rotation);
            bool correct=resized||Changed(t.rotation,yaw);
            if(G.Phase!=ArenaPhase.Ready||server.ArenaActive||account!=0||losing)
            {
                // Never separate a live trial from its challenger, loot or NPC.
                t.SetPositionAndRotation(center,facing);correct=true;
            }
            else
            {
                center=t.position;facing=yaw;
                if(correct)t.rotation=yaw;
                settle=Time.unscaledTime+.7f;
                lastGate=null;nextState=0;
            }
            if(resized)t.localScale=Vector3.one;
            Physics.SyncTransforms();
            if(correct)anchor.Entity.ForcePositionSync();
        }
        void Attach(ArenaAnchor chosen)
        {
            anchor=chosen;hall=anchor.Hall;
            center=anchor.transform.position;facing=Upright(anchor.transform.rotation);
            server.ArenaAppearance=place.appearance;
            settle=Time.unscaledTime+.7f;
            G.ResetArena();
            G.participants=new List<Transform>();
            G.canEnter=Allow;
            G.opponentReady=()=>collecting||server.ArenaSpawned;
            G.onAirlockSealed.AddListener(Seal);
            G.onAdmissionCancelled.AddListener(Release);
            G.onFightStarted.AddListener(Engage);
            G.onArenaReset.AddListener(Release);
            nextState=0;lastGate=null;
        }
        internal string Place(Player p,int difficulty)
        {
            EnsureLoaded();
            if(hall!=null)return "A hall already exists. Remove the empty hall before placing another.";
            if(difficulty<1||difficulty>5)return "Choose difficulty 1 through 5.";
            var c=p.PlayerController;
            var yaw=c.Head==null?0:c.Head.eulerAngles.y;
            Vector3 center=c.PlayerFeetPosition+Quaternion.Euler(0,yaw,0)*new Vector3(0,0,13.8f);
            var prefab=ArenaPrefab.Prefab;
            if(!prefab)return "Hearthring is not registered. Check SyncLib and both ShadeDuelist builds.";
            var chunk=LocationChunkHelper.GetBestContaining(center);
            if(!chunk||!chunk.IsFullyLoaded)return "Stand near a loaded area. The center of the arena must be in a loaded chunk.";
            var created=SpawnHelper.Spawn(prefab.Hash,SpawnData.Default,chunk,center,Quaternion.Euler(0,yaw,0));
            if(!created)return "Could not spawn Hearthring.";
            var previous=place.difficulty;
            try
            {
                RefreshBinding();
                if(!anchor||anchor.Entity!=created)throw new InvalidOperationException("Failed to bind the spawned hall.");
                place.difficulty=difficulty;
                ShadeFiles.WriteAtomic(locationFile,JsonConvert.SerializeObject(place,Formatting.Indented));
                created.ForcePositionSync();
                Send(true);
            }
            catch
            {
                place.difficulty=previous;
                if(anchor&&anchor.Entity==created)Detach();
                if(created&&!created.IsBeingDestroyed)created.SceneDestroy();
                throw;
            }
            return Status();
        }
        internal string Appearance(string input)
        {
            EnsureLoaded();
            if(hall==null)return "Place a hall first.";
            if(G.Phase!=ArenaPhase.Ready)return "Wait for the current duel to finish.";
            int id;
            if(!int.TryParse(input,out id)||id<0||!server.HasAppearance(id))
                return "Use a saved Shade post number or 0 for the default.";
            int before=place.appearance;place.appearance=id;
            try{ShadeFiles.WriteAtomic(locationFile,JsonConvert.SerializeObject(place,Formatting.Indented));}
            catch{place.appearance=before;throw;}
            server.ArenaAppearance=id;
            return "Hearthring appearance: "+(id==0?"Shade default":"saved post #"+id);
        }
        internal string Status()
        {
            EnsureLoaded();
            if(hall==null)return ArenaPrefab.Prefab?"No Hearthring loaded. Spawn Hearthring in the editor or use shade arena place <player> [1-5].":"Hearthring is not registered. Check SyncLib.";
            string reason;
            var ok=Ready(out reason);
            return "Hearthring #"+anchor.Entity.Identifier+" "+G.Phase+", default level "+place.difficulty+", "+picks.Count+" picks, look "+(place.appearance==0?"default":"#"+place.appearance)+", "+(ok?"available":reason)+
                ". Arrival "+G.playerStart.position.ToString("F2")+", portal pivot "+G.portalDoor.position.ToString("F2")+
                ", yaw "+facing.eulerAngles.y.ToString("F1")+", return pad "+G.teleporterSocket.position.ToString("F2")+
                (problem==null?"":" | Last issue: "+problem);
        }
        internal string Remove()
        {
            EnsureLoaded();
            if(hall==null)return "No Hearthring loaded. Approach the hall to load its chunk.";
            if(G.Phase!=ArenaPhase.Ready||server.ArenaActive||account!=0||losing||dirty||!loss.CleanupComplete||ShadeServer.Players().Any(p=>InHall(p.PlayerController.PlayerFeetPosition)))
                return "Empty all rooms before removing the hall.";
            var entity=anchor.Entity;
            entity.SceneDestroy();
            Detach();
            return "Hall removed. Win cooldowns retained.";
        }
        bool Inside(Vector3 pos)=>ArenaAcoustics.InShell(hall.Root.transform.InverseTransformPoint(pos));
        // The contestant's rooms plus the two viewing booths: the hall is only removed when nobody is in any of them.
        bool InHall(Vector3 pos){var p=hall.Root.transform.InverseTransformPoint(pos);return ArenaAcoustics.InShell(p)||ArenaAcoustics.InGallery(p);}
        bool Ready(out string reason)
        {
            reason=null;
            if(!server.Enabled)reason="Shades are disabled.";
            else if(!server.HasAppearance(place.appearance))reason="Missing appearance post. Use shade arena appearance 0.";
            else if(dirty)reason="Saving winner record.";
            else if(!ArenaLoss.Available)reason="ATT death hooks unavailable.";
            else
            {
                var left=LocationChunkHelper.GetBestContaining(G.leftChest.position);
                var right=LocationChunkHelper.GetBestContaining(G.rightChest.position);
                if(!left||!right||!left.IsFullyLoaded||!right.IsFullyLoaded)
                    reason="Move the reward room into loaded ATT chunks before admitting a challenger.";
                else return loot.Validate(out reason);
            }
            return false;
        }
        static string Wait(TimeSpan t){return t.Days+"d "+t.Hours+"h "+t.Minutes+"m";}
        // Rope arrows (ArenaRopeBlock): a point in the hall or a booth, or an arrow stuck in their walls, floor or roof.
        internal bool HoldsRope(Vector3 world)
        {
            if(hall==null||hall.Root==null)return false;
            var p=hall.Root.transform.InverseTransformPoint(world);
            var flat=new Vector3(p.x,0,p.z);
            var n=p+Vector3.down*.5f-(flat.sqrMagnitude>.0001f?flat.normalized*.5f:Vector3.zero);
            foreach(var q in new[]{p,n,p+Vector3.up*.5f})
                if(ArenaAcoustics.InShell(q)||ArenaAcoustics.InGallery(q))return true;
            return false;
        }
        readonly Dictionary<int,float> ropeTold=new Dictionary<int,float>();
        internal void TellRope(Player p)
        {
            int id=p.UserInfo!=null?p.UserInfo.Identifier:0;float last;
            if(ropeTold.TryGetValue(id,out last)&&Time.unscaledTime-last<5)return;
            ropeTold[id]=Time.unscaledTime;
            Tell(p,"Rope arrows do not hold in the Hearthring.");
        }
        void Tell(Player p,string text)
        {
            if(p==null||PlayerCommunicationManager.Instance==null)return;
            try{PlayerCommunicationManager.Instance.SendMessageToPlayer(p,text,5f);}catch{}
        }
        void Tip(Player p,string text)
        {
            if(Time.unscaledTime<lastTip)return;
            lastTip=Time.unscaledTime+5;Tell(p,text);
        }
        bool Allow(Transform t)
        {
            if(Time.unscaledTime<settle)return false;
            Player p;
            if(!t||!bodies.TryGetValue(t,out p)||p==null||p.PlayerController==null||!p.PlayerController.IsAlive||
                !server.ArenaCompatible(p)||Time.unscaledTime<nextTry)return false;
            string why;
            if(!Ready(out why)){Tip(p,"The trial is unavailable.");problem=why;nextTry=Time.unscaledTime+4;return false;}
            return true;
        }
        void Seal()
        {
            if(!Allow(G.Challenger)){G.ResetArena();return;}
            duelist=bodies[G.Challenger];account=duelist.UserInfo.Identifier;
            // A saved but undelivered victory grants passage to the reward room
            // only. It never creates a second fight or changes the win timestamp.
            if(wins.Pending(account))
            {
                collecting=true;rewardLevel=wins.PendingLevel(account);
                Tell(duelist,"Your level "+ArenaLevels.Label(rewardLevel)+" victory is saved. Cross the ring to collect.");
                return;
            }
            level=Pick(account);rewardLevel=level;
            var left=wins.Remaining(account,level,DateTime.UtcNow);practice=left>TimeSpan.Zero;
            if(practice)Tell(duelist,"Practice duel at level "+ArenaLevels.Label(level)+": no loot at this level for "+Wait(left)+". Other levels still pay.");
            else Tell(duelist,"The gate seals. Fighting at level "+ArenaLevels.Label(level)+". A win pays "+ArenaRewards.Summary(level)+".");
            Core.Log("ARENA_LEVEL account="+account+" level="+level+(practice?" practice":""));
            spawnBy=Time.unscaledTime+12;
            if(!server.ArenaCreate(duelist,G.fighterSpawn.position,G.fighterSpawn.eulerAngles.y,level))
                Abort("The Shade could not be summoned.");
        }
        void Engage()
        {
            if(collecting){wonAt=Time.unscaledTime;recorded=true;return;}
            string why=null;
            if(!server.ArenaSpawned||!loss.Begin(duelist,out why)){Abort(why??"The Shade is unavailable.");return;}
            engaged=true;
            fight=new ArenaHistory.Fight{Started=DateTime.UtcNow,Player=duelist.UserInfo.Username??"",Account=account,Difficulty=level,Practice=practice};lastShadeHp=100;lastOnShade=lastOnPlayer=0;
            ArenaAnnounce.Post(ArenaAnnounce.Started(fight.Player,fight.Difficulty,fight.Practice));
            server.ArenaUnlock();
        }
        // The duel now under way, for the fight history (null when there is none).
        ArenaHistory.Fight fight;int lastShadeHp=100,lastOnShade,lastOnPlayer;
        void Snapshot(){int a,b,c;if(server.ArenaStats(out a,out b,out c)){lastShadeHp=a;lastOnShade=b;lastOnPlayer=c;}}
        int PlayerHpPct()
        {
            try{var h=duelist!=null&&duelist.PlayerController!=null?duelist.PlayerController.Health:null;if(h==null||h.MaxHealth<=0)return 0;return Mathf.Clamp(Mathf.CeilToInt(100f*h.Health/h.MaxHealth),0,100);}
            catch{return 0;}
        }
        void Record(string result,string reason,int playerHp)
        {
            var f=fight;if(f==null)return;fight=null;
            Snapshot();
            if(f.Practice&&string.IsNullOrEmpty(reason))reason="practice, no loot";
            var ended=DateTime.UtcNow;int shadeHp=result=="won"?0:lastShadeHp;
            ArenaHistory.Write(ArenaHistory.Line(f,ended,result,reason,shadeHp,playerHp,lastOnShade,lastOnPlayer));
            if(result=="won")ArenaLeaderboard.Refresh();
            int secs=Math.Max(0,(int)Math.Round((ended-f.Started).TotalSeconds));
            ArenaAnnounce.Post(ArenaAnnounce.Ended(f.Player,result,reason,secs,shadeHp,playerHp,lastOnShade,lastOnPlayer,f.Practice));
        }
        void Release()
        {
            Record("stopped","arena reset",PlayerHpPct());
            loss.Cancel();
            server.ArenaEnd();
            loot.Clear();
            duelist=null;account=0;engaged=losing=recorded=awarded=collecting=practice=false;level=ArenaLevels.Default;rewardLevel=0;
            retryAt=faultSince=0;lastTip=0;
        }
        void Abort(string reason)
        {
            problem=reason;nextTry=Time.unscaledTime+4;
            var p=duelist;
            bool returnToStart=p!=null&&p.PlayerController!=null&&p.PlayerController.IsAlive&&Inside(p.PlayerController.PlayerFeetPosition);
            bool due=recorded&&!practice;
            Record(reason=="Contestant departed."?"left":"stopped",reason,PlayerHpPct());
            G.ResetArena();
            if(returnToStart)
            {
                Tell(p,due?"Victory saved. Re-enter later to collect.":"Trial cancelled. No loss penalty.");
                p.PlayerController.ForceTeleportTo(G.playerStart.position);
            }
            Core.Warn("ARENA_CANCEL "+reason);
        }
        void SaveWins()
        {
            saveAt=Time.unscaledTime+3;
            try{wins.Save();dirty=false;}
            catch(Exception e){problem=e.Message;Core.Warn("ARENA_WIN_SAVE "+e.Message);}
        }
        void Victory(float now)
        {
            if(practice)
            {
                // Practice: the exit opens (the return pad is in there) but no chests and no new wait.
                loss.Cancel();engaged=false;recorded=awarded=true;
                Record("won","",PlayerHpPct());
                G.CompleteFight();
                if(duelist!=null)Tell(duelist,"You beat the Shade! Practice run: no loot at this level until its timer is up.");
                Core.Log("ARENA_PRACTICE_WIN account="+account);
                return;
            }
            if(!recorded)
            {
                loss.Cancel();engaged=false;
                if(!wins.Record(account,DateTime.UtcNow,level)){Abort("Duplicate victory rejected.");return;}
                Record("won","",PlayerHpPct());
                recorded=dirty=true;wonAt=now;SaveWins();
            }
            if(duelist==null||!feet.ContainsKey(duelist)||!server.ArenaCompatible(duelist))
            {
                G.ResetArena();return;
            }
            if(dirty)
            {
                if(now-wonAt>30)Abort("Winner record could not be saved.");
                return;
            }
            if(now<retryAt||awarded)return;
            retryAt=now+3;
            string reason;
            if(!loot.Spawn(G.leftChest,G.rightChest,rewardLevel,out reason))
            {
                problem=reason;Core.Warn("ARENA_CHESTS "+reason);
                Tip(duelist,"Victory recorded. Waiting for the reward room.");
                if(now-wonAt>30f)
                {
                    Core.Warn("ARENA_REWARD_PENDING account="+account);
                    Abort("Reward delivery pending.");
                    nextTry=now+10;
                }
                return;
            }
            Core.Log("ARENA_LOOT account="+account+" level="+rewardLevel);
            wins.Delivered(account,rewardLevel);
            dirty=true;SaveWins();
            if(dirty)
            {
                // Neither gate is open yet, so a failed ledger commit can
                // safely roll back this undelivered pair before retrying.
                wins.Defer(account,rewardLevel);loot.Clear();return;
            }
            awarded=true;G.CompleteFight();
            Core.Log("ARENA_WIN account="+account+" level="+rewardLevel+" cooldown=7d at this level");
        }
        // The way home: the middle of the floor ring in the reward room. Small, and it needs a player to
        // stand on it for PadHold seconds, so nobody leaves by walking across the ring to a chest.
        internal const float PadRadius=.45f,PadHold=3f;
        readonly Dictionary<int,float> padSince=new Dictionary<int,float>();
        internal static bool OnPad(Vector3 padLocal){return padLocal.x*padLocal.x+padLocal.z*padLocal.z<=PadRadius*PadRadius&&padLocal.y>-.5f&&padLocal.y<1.5f;}
        void ReturnPad(Player p,Vector3 pos)
        {
            int id=p.UserInfo.Identifier;
            if(!OnPad(G.teleporterSocket.InverseTransformPoint(pos))){padSince.Remove(id);return;}
            float now=Time.unscaledTime,since;
            if(!padSince.TryGetValue(id,out since)){padSince[id]=now;Tell(p,"Stand still for 3 seconds to return to spawn. Step off to stay.");return;}
            if(now-since<PadHold)return;
            padSince.Remove(id);
            var home=p.GetSpawnPosition(true);
            Core.Log("ARENA_RETURN account="+id+" to="+home.ToString("F1"));
            p.PlayerController.ForceTeleportTo(home);
        }
        void Gather()
        {
            G.participants.Clear();bodies.Clear();near.Clear();
            foreach(var p in ShadeServer.Players())
            {
                var pos=p.PlayerController.PlayerFeetPosition;
                if((pos-center).sqrMagnitude>24*24)continue;
                if(InHall(pos)&&ArenaPets.SendHome(p,Time.unscaledTime))Tell(p,"Pets are not allowed in the Hearthring. Yours was sent to storage.");
                ReturnPad(p,pos);
                Board(p);
                Transform t;
                if(!feet.TryGetValue(p,out t)||!t)
                {
                    t=new GameObject("Contestant position").transform;
                    t.SetParent(hall.Root.transform,false);feet[p]=t;
                }
                t.position=pos;bodies[t]=p;G.participants.Add(t);
            }
            foreach(var id in shown.Keys.Where(k=>!near.Contains(k)).ToList())shown.Remove(id);
            foreach(var id in touching.Keys.Where(k=>!near.Contains(k)).ToList())touching.Remove(id);
            stale.Clear();
            foreach(var item in feet)if(!item.Value||!bodies.ContainsKey(item.Value))stale.Add(item.Key);
            foreach(var p in stale){if(feet[p])Object.Destroy(feet[p].gameObject);feet.Remove(p);}
        }
        int Pick(int id){int l;return picks.TryGetValue(id,out l)&&ArenaLevels.Valid(l)?l:(ArenaLevels.Valid(place.difficulty)?place.difficulty:ArenaLevels.Default);}
        // A hand held on a row of the difficulty board for TouchHold seconds picks that level for this player only.
        void Board(Player p)
        {
            int id=p.UserInfo.Identifier;if(id==0)return;near.Add(id);
            var c=p.PlayerController;int row=0;
            if(c.IsAlive)foreach(var hand in new[]{c.LeftController,c.RightController})
            {
                if(hand==null)continue;
                row=ArenaLevels.RowAt(hall.Root.transform.InverseTransformPoint(hand.transform.position));
                if(row!=0)break;
            }
            float now=Time.unscaledTime;KeyValuePair<int,float> held;
            if(row==0)touching.Remove(id);
            else if(!touching.TryGetValue(id,out held)||held.Key!=row)touching[id]=new KeyValuePair<int,float>(row,now);
            else if(now-held.Value>=TouchHold&&Pick(id)!=row)
            {
                picks[id]=row;
                var wait=wins!=null?wins.Remaining(id,row,DateTime.UtcNow):TimeSpan.Zero;
                Tell(p,"Difficulty "+ArenaLevels.Label(row)+". "+(wait>TimeSpan.Zero?"You won this level's loot already: practice only for "+Wait(wait)+".":"A win pays "+ArenaRewards.Summary(row)+"."));
                Core.Log("ARENA_LEVEL_PICK account="+id+" level="+row);
            }
            int want=Pick(id),sent;
            if(server.ArenaCompatible(p)&&(!shown.TryGetValue(id,out sent)||sent!=want))
            {shown[id]=want;server.ArenaSendTo(p,ArenaHall.Prefix+"pick|"+want.ToString(ArenaHall.Inv));}
        }
        void Send(bool force)
        {
            float now=Time.unscaledTime;
            if(!force&&now<nextState)return;
            if(hall==null){nextState=now+5;server.ArenaSend(ArenaHall.Prefix+"off");return;}
            string key=string.Format(ArenaHall.Inv,"{0:F3}|{1:F3}|{2:F3}",G.outer.fraction,G.inner.fraction,G.exit.fraction);
            if(!force&&key==lastGate&&now<heartbeat)return;
            lastGate=key;heartbeat=now+1;nextState=now+.06f;
            server.ArenaSend(ArenaHall.Prefix+anchor.Entity.Identifier.ToString(ArenaHall.Inv)+"|"+key);
        }
        float heartbeat;
        internal void Update()
        {
            float now=Time.unscaledTime;
            try
            {
                if(!loaded&&now<lastWarn)return;
                EnsureLoaded();
                if(dirty&&now>=saveAt)SaveWins();
                if(hall==null){Send(false);return;}
                Gather();
                if(losing)
                {
                    loss.Tick();
                    if(loss.CleanupComplete)G.ResetArena();
                }
                else if(engaged&&loss.Defeated)
                {
                    losing=true;engaged=false;
                    Record("lost","",0);
                    server.ArenaEnd();loss.FinishLoss();loss.Tick();
                }
                else if(G.Phase==ArenaPhase.Fighting&&(recorded||account!=0&&server.ArenaVictor==account))
                {
                    Victory(now);
                }
                else if(account!=0&&G.Phase!=ArenaPhase.Cleared)
                {
                    if(!feet.ContainsKey(duelist)||!server.ArenaCompatible(duelist)||!Inside(duelist.PlayerController.PlayerFeetPosition))
                        Abort("Contestant departed.");
                    else if(!collecting&&(!server.Enabled||!server.ArenaActive||(!server.ArenaSpawned&&(now>spawnBy||G.Phase!=ArenaPhase.Sealing))))
                        Abort("Shade unavailable.");
                    else if(engaged&&loss.CleanupComplete)Abort("Death tracking unavailable.");
                }
                if(!losing)G.Tick(Time.unscaledDeltaTime);
                Send(false);
                faultSince=0;
            }
            catch(Exception e)
            {
                if(now>=lastWarn){Core.Warn("ARENA_UPDATE "+e);lastWarn=now+10;}
                if(faultSince==0)faultSince=now;
                if(hall!=null&&account!=0&&now-faultSince>8&&!losing&&!recorded)
                    try{Abort("Technical interruption.");}catch{}
            }
        }
    }
}
using System;
using System.Globalization;
using System.Reflection;
using ATT.Character.QuickAccessMenu;
using Alta.Networking;
using HarmonyLib;
using UnityEngine;

namespace ShadeDuelistMod {
 // The client's side of the silent command channel: a ping (with a nonce)
 // that a server running the mod answers, which also measures the round trip
 // used to lead the Shade's timeline; and reports of what touched what.
 internal sealed class ShadeClientNet {
  object observedServer,observedPlayer;string nonce;float nextPingAt,retry=1f,pingSentAt=-1;bool acknowledged;
  internal float Rtt=.12f;
  internal bool Available {get{return acknowledged&&observedServer!=null&&ReferenceEquals(observedServer,JoinedServerInfo.Current)&&ReferenceEquals(observedPlayer,Player.Current);}}
  // Seconds the server's timeline is ahead of what the last message said when it arrives.
  internal float Lead {get{return Mathf.Clamp(Rtt*.5f,.02f,.2f);}}
  float windowStart;int inWindow;

  internal void Update(){
   object server=JoinedServerInfo.Current,player=Player.Current;
   if(!ReferenceEquals(server,observedServer)||!ReferenceEquals(player,observedPlayer)){observedServer=server;observedPlayer=player;nonce=null;nextPingAt=0;retry=1f;acknowledged=false;pingSentAt=-1;}
   if(server==null||player==null||Time.unscaledTime<nextPingAt)return;
   if(nonce==null)nonce=ArenaHall.Hello+Guid.NewGuid().ToString("N").Substring(ArenaHall.Hello.Length);
   bool sent=ClientCommandBridge.Send(ShadeProtocol.PingCommand(nonce));
   if(sent&&pingSentAt<0)pingSentAt=Time.unscaledTime;
   nextPingAt=Time.unscaledTime+(sent?(acknowledged?(ShadeView.AnyActive?4f:15f):retry):1f);
   if(sent&&!acknowledged)retry=Math.Min(retry*2f,30f);
  }
  internal void Confirm(string received){
   if(string.IsNullOrEmpty(nonce)||!string.Equals(nonce,received,StringComparison.Ordinal)||!ReferenceEquals(observedServer,JoinedServerInfo.Current))return;
   if(pingSentAt>0){float sample=Time.unscaledTime-pingSentAt;if(sample>0&&sample<2f)Rtt=acknowledged?Mathf.Lerp(Rtt,sample,.3f):sample;pingSentAt=-1;}
   if(!acknowledged)Core.Log("SHADE_SERVER_READY rtt="+Rtt.ToString("0.000",CultureInfo.InvariantCulture));
   acknowledged=true;
  }
  // Judge reports (hit, blocked, parried) and gear touches have separate budgets so touches never crowd out a block.
  int gearInWindow;
  internal void Report(ShadeProtocol.Report r,bool judge){
   if(!Available)return;float now=Time.unscaledTime;
   if(now-windowStart>1f){windowStart=now;inWindow=0;gearInWindow=0;}
   if(judge?++inWindow>12:++gearInWindow>6)return;
   ClientCommandBridge.Send(ShadeProtocol.ReportCommand(r));
  }
 }

 internal static class ClientCommandBridge {
  static readonly FieldInfo InstanceField=AccessTools.Field(typeof(CommandSync),"Instance");
  static readonly FieldInfo CommandField=AccessTools.Field(typeof(CommandSync),"commandToSync");
  static readonly FieldInfo SyncField=AccessTools.Field(typeof(CommandSync),"syncCommand");
  static readonly MethodInfo Setup=AccessTools.Method(typeof(CommandSync),"SetupPlayerForCommand");
  internal static bool Send(string command){
   try{
    var sync=InstanceField==null?null:InstanceField.GetValue(null) as CommandSync;
    var method=SyncField==null||sync==null?null:SyncField.GetValue(sync) as MethodSync;
    Alta.Networking.Scripts.Player.IPlayer player=Player.Current;
    if(player==null||CommandField==null||method==null||Setup==null)return false;
    var prepared=Setup.Invoke(null,new object[]{command,player}) as string;
    if(string.IsNullOrEmpty(prepared))return false;
    CommandField.SetValue(sync,prepared);method.SendToChunks(new Alta.Networking.Scripts.Player.IPlayer[0]);
    return true;
   }catch(Exception e){Core.Warn("SHADE_SEND_FAILED "+e.Message);return false;}
  }
 }

 // Swallows the Shade protocol messages so they never show as text.
 internal static class ShadeMessagePatch {
  internal static void SerializedPostfix(PlayerTextMessage __instance,Alta.Serialization.Stream stream){if(!stream.IsReading)return;Handle(__instance.Message);}
  static bool Ours(string message){return message!=null&&message.Length>=10&&message[0]=='S'&&(message.StartsWith(ArenaHall.Prefix,StringComparison.Ordinal)||message.StartsWith(ShadeProtocol.StatePrefix,StringComparison.Ordinal)||message.StartsWith(ShadeProtocol.ReadyPrefix,StringComparison.Ordinal)||message.StartsWith(ShadeProtocol.GearPrefix,StringComparison.Ordinal)||message.StartsWith(ShadeProtocol.GonePrefix,StringComparison.Ordinal));}
  // Already handled when the message was read off the network: only keep it off the screen.
  internal static bool DisplayPrefix(ref string message){return !Ours(message);}
  static void Handle(string message){
   if(!Ours(message))return;
   var net=Core.Instance!=null?Core.Instance.Net:null;
   if(message.StartsWith(ArenaHall.Prefix,StringComparison.Ordinal)){
    if(net!=null&&net.Available)ArenaClient.Receive(message.Substring(ArenaHall.Prefix.Length));
    return;
   }
   if(message.StartsWith(ShadeProtocol.ReadyPrefix,StringComparison.Ordinal)){if(net!=null)net.Confirm(message.Substring(ShadeProtocol.ReadyPrefix.Length));return;}
   if(message.StartsWith(ShadeProtocol.StatePrefix,StringComparison.Ordinal)){
    ShadeState state;
    if(net!=null&&net.Available&&ShadeProtocol.TryParse(message.Substring(ShadeProtocol.StatePrefix.Length),out state))ShadeView.Receive(state);
    return;
   }
   if(message.StartsWith(ShadeProtocol.GearPrefix,StringComparison.Ordinal)){
    uint id,hash;GearSpec sword,shield;string armor;
    if(ShadeProtocol.TryParseGear(message.Substring(ShadeProtocol.GearPrefix.Length),out id,out hash,out sword,out shield,out armor))ShadeView.ReceiveGear(hash,sword,shield,armor);
    else Core.Warn("SHADE_GEAR_BAD message");
    return;
   }
   if(message.StartsWith(ShadeProtocol.GonePrefix,StringComparison.Ordinal)){
    uint id;if(uint.TryParse(message.Substring(ShadeProtocol.GonePrefix.Length),NumberStyles.None,CultureInfo.InvariantCulture,out id))ShadeView.Gone(id);
    return;
   }
  }
 }
}
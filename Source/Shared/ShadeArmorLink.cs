using System;
using System.Reflection;
using UnityEngine;

namespace ShadeDuelistMod {
 // Armor comes from the Player Armor mod (0.11.9 or newer), found at run time
 // so Shade Duelist still loads and works without it. Player Armor owns the
 // armor "look" text: we only store it, send it and hand it back.
 internal static class ShadeArmorLink {
  internal const string Missing="Armor needs the Player Armor mod, version 0.11.9 or newer, on the server and on players' PCs.";
  static bool searched;static Type api;
  static MethodInfo worn,set,describe;
  static Func<Component,object> create;static Func<object,string,bool,bool> update;static Action<object> dispose;

  static void Find(){
   if(searched)return;searched=true;
   try{
    foreach(var a in AppDomain.CurrentDomain.GetAssemblies()){
     Type t=null;try{t=a.GetType("PlayerArmorMod.PlayerArmorApi",false);}catch{}
     if(t!=null){api=t;break;}
    }
    if(api==null)return;
    const BindingFlags F=BindingFlags.Public|BindingFlags.Static;var str=typeof(string);var strRef=str.MakeByRefType();
    worn=api.GetMethod("TryDescribeWorn",F,null,new[]{typeof(PlayerController),strRef},null);
    set=api.GetMethod("TryDescribeSet",F,null,new[]{str,typeof(uint),str,strRef,strRef},null);
    describe=api.GetMethod("DescribeLook",F,null,new[]{str},null);
    var c=api.GetMethod("CreateMannequin",F,null,new[]{typeof(Component)},null);
    var u=api.GetMethod("UpdateMannequin",F,null,new[]{typeof(object),str,typeof(bool)},null);
    var d=api.GetMethod("DisposeMannequin",F,null,new[]{typeof(object)},null);
    if(c!=null&&u!=null&&d!=null){
     create=(Func<Component,object>)Delegate.CreateDelegate(typeof(Func<Component,object>),c);
     update=(Func<object,string,bool,bool>)Delegate.CreateDelegate(typeof(Func<object,string,bool,bool>),u);
     dispose=(Action<object>)Delegate.CreateDelegate(typeof(Action<object>),d);
    }
    Core.Log("SHADE_ARMOR_LINK player_armor=found looks="+(set!=null)+" mannequin="+(create!=null));
   }catch(Exception e){Core.Warn("SHADE_ARMOR_LINK_FAILED "+e.Message);}
  }

  // Looks are Player Armor's own text: keep them short and plain.
  internal static bool PlainLook(string look){
   if(string.IsNullOrEmpty(look))return true;if(look.Length>1024)return false;
   foreach(var ch in look)if(!(ch>='0'&&ch<='9'||ch>='A'&&ch<='Z'||ch>='a'&&ch<='z'||ch=='-'||ch=='.'||ch=='_'))return false;
   return true;
  }

  // ---- server
  internal static bool CanDescribe {get{Find();return set!=null&&describe!=null;}}
  internal static bool TryWorn(PlayerController player,out string look){
   look=null;Find();if(worn==null||player==null)return false;
   var args=new object[]{player,null};
   try{if(!(bool)worn.Invoke(null,args))return false;}catch(Exception e){Core.Warn("SHADE_ARMOR_WORN_FAILED "+e.GetBaseException().Message);return false;}
   look=args[1] as string;return PlainLook(look);
  }
  internal static bool TrySet(string name,uint material,string current,out string look,out string error){
   look=null;error=null;Find();if(set==null){error=Missing;return false;}
   var args=new object[]{name,material,current,null,null};
   try{
    bool ok=(bool)set.Invoke(null,args);look=args[3] as string;error=args[4] as string;
    if(ok&&!PlainLook(look)){error="Player Armor gave an armor look this version cannot store.";return false;}
    return ok;
   }catch(Exception e){error="Player Armor failed: "+e.GetBaseException().Message;return false;}
  }
  internal static string Describe(string look){
   if(string.IsNullOrEmpty(look))return "no armor";Find();
   if(describe==null)return "armor (Player Armor not loaded)";
   try{return describe.Invoke(null,new object[]{look}) as string??"armor this Player Armor version does not know";}catch{return "armor";}
  }

  // ---- client: draws the look on his body
  internal static bool CanDraw {get{Find();return create!=null;}}
  internal static object Create(Component handler){Find();if(create==null||handler==null)return null;try{return create(handler);}catch(Exception e){Core.Warn("SHADE_ARMOR_CREATE_FAILED "+e.GetBaseException().Message);return null;}}
  internal static bool Update(object mannequin,string look,bool visible){return mannequin!=null&&update!=null&&update(mannequin,look,visible);}
  internal static void Dispose(object mannequin){if(mannequin==null||dispose==null)return;try{dispose(mannequin);}catch{}}
 }
}

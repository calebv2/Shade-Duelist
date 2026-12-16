using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alta.Networking;
using UnityEngine;

namespace ShadeDuelistMod {
 // Turns "katana", "Short Sword", a prefab hash or the item a player holds
 // into a gear description the clients draw in the Shade's hands.
 internal static class ShadeGearServer {
  internal const uint KatanaPrefab=34994u,ShortSwordPrefab=38566u,ShieldPrefab=61656u,SmallShieldPrefab=63498u,RustyShieldPrefab=20684u;
  internal const uint Valyan=31502u;      // "Evinon Steel Alloy" = Valyan in the metal tiers
  internal const uint Darksteel=55232u;   // "Darksteel Alloy": the tier above Valyan (looks come from Usable Darksteel)
  // A crafted longsword, put together the way the game joins it: Short Handle, Large Guard (T shape),
  // Large Longsword Blade and a Pommel. Offsets come from the parts' own joint slots and inserts.
  internal const uint LongswordHandle=42230u,LongswordGuard=23552u,LongswordBlade=56124u,LongswordPommel=15658u;
  internal static GearSpec Longsword(string metal){
   var m=string.IsNullOrEmpty(metal)?new string[0]:new[]{metal};var g=new GearSpec();
   g.Parts.Add(new GearPart{Prefab=LongswordHandle,Materials=new string[0],Position=Vector3.zero,Rotation=Quaternion.identity});
   g.Parts.Add(new GearPart{Prefab=LongswordGuard,Materials=m,Position=new Vector3(0,.1327f,0),Rotation=Quaternion.identity});
   g.Parts.Add(new GearPart{Prefab=LongswordBlade,Materials=m,Position=new Vector3(0,.1529f,0),Rotation=Quaternion.identity});
   g.Parts.Add(new GearPart{Prefab=LongswordPommel,Materials=m,Position=new Vector3(0,-.1322f,0),Rotation=Quaternion.identity});
   return g;
  }
  internal static readonly string DefaultSword=Longsword(Darksteel.ToString(CultureInfo.InvariantCulture)).Encode();
  // 0.1.0's default (Valyan katana): posts still holding it move to the new default.
  internal static readonly string OldDefaultSword=GearSpec.Single(KatanaPrefab,Valyan.ToString(CultureInfo.InvariantCulture),"").Encode();
  internal static bool IsLongsword(string item){var k=(item??"").Replace(" ","").Replace("_","");return k.Equals("longsword",StringComparison.OrdinalIgnoreCase);}
  internal static readonly string DefaultShield=GearSpec.Single(ShieldPrefab,"","").Encode();
  // Armor out of the box: the full Blight Ripper set, as made. Needs Player Armor 0.11.9+ and the
  // Blight Ripper Armor add-on (server and PCs); without Player Armor he wears none.
  internal const string DefaultArmor="default";
  static string defaultLook;static float nextDefaultTry;
  internal static string ArmorLook(string stored){
   if(stored!=DefaultArmor)return stored??"";
   if(defaultLook!=null)return defaultLook;
   if(UnityEngine.Time.unscaledTime<nextDefaultTry)return "";nextDefaultTry=UnityEngine.Time.unscaledTime+30f;
   if(!ShadeArmorLink.CanDescribe)return "";
   string look,error;
   if(ShadeArmorLink.TrySet("blight ripper",0,"",out look,out error)){defaultLook=look;return look;}
   Core.Warn("SHADE_ARMOR_DEFAULT_FAILED "+error);return "";
  }
  static readonly CultureInfo Inv=CultureInfo.InvariantCulture;

  internal static readonly Dictionary<string,uint> Presets=new Dictionary<string,uint>(StringComparer.OrdinalIgnoreCase){
   {"katana",KatanaPrefab},{"shortsword",ShortSwordPrefab},{"sword",ShortSwordPrefab},
   {"shield",ShieldPrefab},{"large",ShieldPrefab},{"largeshield",ShieldPrefab},{"metal",ShieldPrefab},{"metalshield",ShieldPrefab},
   {"small",SmallShieldPrefab},{"smallshield",SmallShieldPrefab},{"rusty",RustyShieldPrefab},{"rustyshield",RustyShieldPrefab},
  };

  internal static NetworkPrefab Resolve(string item,out string error){
   error=null;var q=(item??"").Trim();if(q.Length==0){error="Name an item (longsword, katana, shortsword, shield, small, rusty), a prefab name or a prefab hash.";return null;}
   uint hash;NetworkPrefab p=null;
   var key=q.Replace(" ","").Replace("_","");
   if(Presets.TryGetValue(key,out hash))p=Prefab(hash);
   else if(uint.TryParse(q,NumberStyles.None,Inv,out hash))p=Prefab(hash);
   else{
    var lower=q.Replace('_',' ').ToLowerInvariant();
    try{p=PrefabManager.GetPrefab(lower)??PrefabManager.GetPrefab(lower.Replace(" ",""));}catch{}
    if(p==null)try{p=PrefabManager.AllPrefabs.FirstOrDefault(x=>x!=null&&x.name.Replace(" ","").Replace("_","").Equals(key,StringComparison.OrdinalIgnoreCase));}catch{}
   }
   if(p==null){error="No item prefab \""+q+"\". Try longsword, katana, shortsword, shield, small, rusty, an exact prefab name (\"Short Sword\") or a hash.";return null;}
   if(p.GetComponent<Pickup>()==null){error=p.name+" is not something a hand can hold.";return null;}
   return p;
  }
  static NetworkPrefab Prefab(uint hash){try{return PrefabManager.GetPrefab(hash);}catch{return null;}}

  static readonly Dictionary<string,string> MetalAliases=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
   {"darksteel","55232"},{"valyan","31502"},{"evinon","31502"},{"orchi","16222"},{"viridium","16222"},{"carsi","24094"},{"palladium","24094"},
  };
  // A physical material by name or hash ("Evinon Steel Alloy", "evinon", 12345). Empty = the item's own.
  internal static bool Material(string name,out string token,out string error){
   token="";error=null;var q=(name??"").Trim();
   if(q.Length==0||q.Equals("default",StringComparison.OrdinalIgnoreCase)||q.Equals("own",StringComparison.OrdinalIgnoreCase))return true;
   PhysicalMaterial m=null;uint hash;
   string alias;if(MetalAliases.TryGetValue(q.Replace(" ","").Replace("_",""),out alias))q=alias;
   try{if(uint.TryParse(q,NumberStyles.None,Inv,out hash))m=Alta.HashedGeneralValue<PhysicalMaterial>.Get(hash);}catch{}
   if(m==null){
    var want=q.Replace('_',' ');
    try{
     var all=Resources.FindObjectsOfTypeAll<PhysicalMaterial>().Where(x=>x!=null).ToArray();
     m=all.FirstOrDefault(x=>x.name.Equals(want,StringComparison.OrdinalIgnoreCase))??
       all.Where(x=>x.name.IndexOf(want,StringComparison.OrdinalIgnoreCase)>=0).OrderBy(x=>x.name.Length).FirstOrDefault();
    }catch{}
   }
   if(m==null){error="No metal or material \""+q+"\" (try darksteel, valyan, mythril, iron, gold, copper, silver).";return false;}
   token=m.Hash.ToString(Inv);return true;
  }

  // What the player holds in each hand: a weapon for his sword hand, a shield (or anything else) for the other.
  internal static bool Capture(Player player,out string sword,out string shield,out string what){
   sword=shield=null;what="";
   var c=player!=null?player.PlayerController:null;if(c==null)return false;
   Pickup right=Held(c.RightController),left=Held(c.LeftController);
   Pickup weapon=null,offhand=null;
   if(right!=null&&!ShadeSeen.IsShield(right))weapon=right;else if(left!=null&&!ShadeSeen.IsShield(left))weapon=left;
   if(left!=null&&left!=weapon)offhand=left;else if(right!=null&&right!=weapon)offhand=right;
   var names=new List<string>();
   if(weapon!=null){var g=Capture(weapon);if(g!=null){g.Tint="";sword=g.Encode();names.Add(weapon.name+" as his sword");}}
   if(offhand!=null){var g=Capture(offhand);if(g!=null){g.Tint="";shield=g.Encode();names.Add(offhand.name+" as his shield");}}
   what=string.Join(" and ",names.ToArray());
   return sword!=null||shield!=null;
  }
  static Pickup Held(Controller c){return c!=null&&c.Interactor!=null?c.Interactor.InteractingWith as Pickup:null;}

  internal static GearSpec Capture(Pickup item){
   var root=item.GetComponent<NetworkPrefab>()??item.GetComponentInParent<NetworkPrefab>();if(root==null)return null;
   var parts=new List<NetworkPrefab>{root};
   foreach(var p in root.GetComponentsInChildren<NetworkPrefab>(true))if(p!=null&&!parts.Contains(p))parts.Add(p);
   // Attached parts that are chunk children rather than transform children.
   var queue=new Queue<NetworkEntity>();if(root.Entity!=null)queue.Enqueue(root.Entity);int guard=0;
   while(queue.Count>0&&guard++<64){
    var e=queue.Dequeue();IEnumerable<NetworkEntity> kids;try{kids=e.Children.ToArray();}catch{continue;}
    foreach(var k in kids){if(k==null)continue;var p=k.Prefab;if(p!=null&&!parts.Contains(p)){parts.Add(p);queue.Enqueue(k);}}
   }
   var spec=new GearSpec();var rt=root.transform;
   foreach(var p in parts){
    if(spec.Parts.Count>=12)break;
    var t=p.transform;
    var mats=new List<string>();
    foreach(var m in p.GetComponentsInChildren<PhysicalMaterialPart>(true)){
     if(m==null||m.GetComponentInParent<NetworkPrefab>()!=p)continue;
     mats.Add(m.PhysicalMaterial!=null?m.PhysicalMaterial.Hash.ToString(Inv):"");
    }
    spec.Parts.Add(new GearPart{Prefab=p.Hash,Materials=mats.ToArray(),Position=rt.InverseTransformPoint(t.position),Rotation=Quaternion.Inverse(rt.rotation)*t.rotation});
   }
   return spec;
  }

  internal static string Describe(string text){
   GearSpec g;if(!GearSpec.TryParse(text,out g))return "invalid";if(g.Empty)return "nothing";
   var names=new List<string>();
   foreach(var p in g.Parts){var prefab=Prefab(p.Prefab);names.Add(prefab!=null?prefab.name:p.Prefab.ToString(Inv));}
   var first=g.Parts.Any(x=>x.Prefab==LongswordBlade)?"Longsword":names[0]+(names.Count>1?" (+"+(names.Count-1)+" parts)":"");
   var mats=g.Parts.SelectMany(p=>p.Materials).Where(m=>m.Length>0).Distinct().Select(MaterialName).ToArray();
   return first+(mats.Length>0?" in "+string.Join("/",mats):"")+(g.Tint.Length>0?", "+g.Tint+" look":"");
  }
  internal static string MaterialName(string token){
   uint hash;if(!uint.TryParse(token,NumberStyles.None,Inv,out hash))return token.Replace('_',' ');
   try{var m=Alta.HashedGeneralValue<PhysicalMaterial>.Get(hash);return m!=null?m.name:token;}catch{return token;}
  }
 }

}

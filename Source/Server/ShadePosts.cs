using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace ShadeDuelistMod {
 // One place a Shade guards. Saved in UserData/ShadeDuelist/posts.json.
 internal sealed class ShadePost {
  public int id;
  public float x,y,z,yaw;
  public string name="Shade";
  public int difficulty=3;          // 1 (novice) .. 5 (master)
  public float health=1f;           // multiplier on his health
  public float damage=1f;           // multiplier on the damage he deals
  public float respawn=90f;         // seconds after he falls
  public float leash=14f;           // how far from his post he will chase
  public float aggro=7f;            // how close a challenger must come to wake him
  public bool mirror=true;          // copies his challenger's weapon hand and side steps
  public string outfit="challenger";// challenger | saved | none
  public int outfitBytes;public uint[] outfitData;public string outfitFrom;
  public string sword=ShadeGearServer.DefaultSword;   // what he holds (see GearSpec); default: Darksteel longsword
  public string shield=ShadeGearServer.DefaultShield; // default: the large metal shield
  public string gearFrom;
  public string armor=ShadeGearServer.DefaultArmor; // "default" (full Blight Ripper set), "" = none, or a Player Armor look
  public string armorFrom;
  public bool enabled=true;
  [JsonIgnore] internal UnityEngine.Vector3 Position {get{return new UnityEngine.Vector3(x,y,z);}set{x=value.x;y=value.y;z=value.z;}}
  internal void Clamp(){
   difficulty=Math.Max(1,Math.Min(5,difficulty));
   health=Clamp(health,.25f,5);damage=Clamp(damage,0,5);respawn=Clamp(respawn,10,3600);leash=Clamp(leash,4,40);aggro=Clamp(aggro,2,20);
   if(string.IsNullOrWhiteSpace(name))name="Shade";if(name.Length>32)name=name.Substring(0,32);
   if(outfit!="challenger"&&outfit!="saved"&&outfit!="none")outfit="challenger";
   if(armor==null||!ShadeArmorLink.PlainLook(armor))armor="";
   GearSpec g;if(sword==null||!GearSpec.TryParse(sword,out g)||sword==ShadeGearServer.OldDefaultSword)sword=ShadeGearServer.DefaultSword;if(shield==null||!GearSpec.TryParse(shield,out g))shield=ShadeGearServer.DefaultShield;
  }
  static float Clamp(float v,float a,float b){return float.IsNaN(v)?a:Math.Max(a,Math.Min(b,v));}
 }

 internal sealed class ShadeSettings {
  public int version=2;
  public bool enabled=true;
  public bool requireMod=true;      // only players running the client mod can wake him and be fought
  public float refDamage=2f;        // native weapon damage that counts as one standard hit
  public int nextId=1;
  public List<ShadePost> posts=new List<ShadePost>();
 }

 internal sealed class ShadePostStore {
  readonly string path;
  internal ShadeSettings Data=new ShadeSettings();
  internal ShadePostStore(string path){this.path=Path.GetFullPath(path);}
  internal string FilePath {get{return path;}}
  internal bool TryLoad(out string error){
   error=null;
   try{
    if(!File.Exists(path)){Data=new ShadeSettings();return true;}
    if(new FileInfo(path).Length>1<<20)throw new InvalidDataException("posts.json is too large");
    var next=JsonConvert.DeserializeObject<ShadeSettings>(File.ReadAllText(path))??new ShadeSettings();
    if(next.posts==null)next.posts=new List<ShadePost>();
    var seen=new HashSet<int>();
    next.posts.RemoveAll(p=>p==null||p.id<=0||!seen.Add(p.id)||float.IsNaN(p.x)||float.IsNaN(p.y)||float.IsNaN(p.z));
    foreach(var p in next.posts){p.Clamp();if(p.id>=next.nextId)next.nextId=p.id+1;}
    if(next.refDamage<=0||float.IsNaN(next.refDamage))next.refDamage=2f;
    // 0.4.0: a standard hit is now a native hit of 2 (was 4). A file that still holds the old default follows it.
    if(next.version<2){if(Math.Abs(next.refDamage-4f)<.001f)next.refDamage=2f;next.version=2;}
    Data=next;return true;
   }catch(Exception e){error=e.Message;return false;}
  }
  internal bool TrySave(out string error){
   error=null;
   try{ShadeFiles.WriteAtomic(path,JsonConvert.SerializeObject(Data,Formatting.Indented));return true;}
   catch(Exception e){error=e.Message;return false;}
  }
 }
}

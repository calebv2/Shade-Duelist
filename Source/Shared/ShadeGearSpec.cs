using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace ShadeDuelistMod {
 // What a Shade holds in one hand: one or more item prefabs (a crafted weapon
 // is a handle with its blade, guard and pommel attached), each at its pose in
 // the root item's space and with the metal it is made of, plus a look.
 //   text form: <tint>~<part>;<part>...   part: prefab,material+material,px,py,pz,rx,ry,rz,rw
 // Materials are physical material hashes or names (spaces as '_'); empty = the prefab's own.
 internal sealed class GearPart {
  internal uint Prefab;internal string[] Materials=new string[0];internal Vector3 Position;internal Quaternion Rotation=Quaternion.identity;
 }
 internal sealed class GearSpec {
  internal const string None="none";
  internal string Tint="";internal readonly List<GearPart> Parts=new List<GearPart>();
  static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
  internal bool Empty {get{return Parts.Count==0;}}

  internal static GearSpec Single(uint prefab,string material,string tint){
   var g=new GearSpec{Tint=Clean(tint)};
   g.Parts.Add(new GearPart{Prefab=prefab,Materials=string.IsNullOrEmpty(material)?new string[0]:new[]{Clean(material)}});
   return g;
  }
  internal static string Clean(string s){
   if(string.IsNullOrEmpty(s))return "";var b=new StringBuilder();
   foreach(var c in s.Trim()){if(char.IsLetterOrDigit(c)||c=='_'||c=='-'||c=='.')b.Append(c);else if(c==' ')b.Append('_');}
   return b.Length>48?b.ToString(0,48):b.ToString();
  }
  internal string Encode(){
   if(Parts.Count==0)return None;
   var b=new StringBuilder(Clean(Tint)).Append('~');
   for(int i=0;i<Parts.Count&&i<12;i++){
    var p=Parts[i];if(i>0)b.Append(';');
    b.Append(p.Prefab.ToString(Inv)).Append(',');
    for(int m=0;m<p.Materials.Length&&m<6;m++){if(m>0)b.Append('+');b.Append(Clean(p.Materials[m]));}
    var q=p.Rotation;
    foreach(var v in new[]{p.Position.x,p.Position.y,p.Position.z,q.x,q.y,q.z,q.w})b.Append(',').Append(v.ToString("0.####",Inv));
   }
   return b.ToString();
  }
  internal static bool TryParse(string text,out GearSpec spec){
   spec=new GearSpec();
   if(string.IsNullOrEmpty(text)||text==None)return true;
   if(text.Length>1500)return false;
   int tilde=text.IndexOf('~');if(tilde<0)return false;
   spec.Tint=Clean(text.Substring(0,tilde));
   foreach(var chunk in text.Substring(tilde+1).Split(';')){
    var f=chunk.Split(',');if(f.Length!=9)return false;
    var p=new GearPart();if(!uint.TryParse(f[0],NumberStyles.None,Inv,out p.Prefab)||p.Prefab==0)return false;
    p.Materials=f[1].Length==0?new string[0]:f[1].Split('+');
    var v=new float[7];
    for(int i=0;i<7;i++)if(!float.TryParse(f[i+2],NumberStyles.Float,Inv,out v[i])||float.IsNaN(v[i])||Mathf.Abs(v[i])>10f)return false;
    p.Position=new Vector3(v[0],v[1],v[2]);var q=new Quaternion(v[3],v[4],v[5],v[6]);
    float n=Mathf.Sqrt(q.x*q.x+q.y*q.y+q.z*q.z+q.w*q.w);p.Rotation=n<1e-4f?Quaternion.identity:new Quaternion(q.x/n,q.y/n,q.z/n,q.w/n);
    spec.Parts.Add(p);if(spec.Parts.Count>12)return false;
   }
   return true;
  }
  // A stable id for the pair a Shade holds, so clients know when to ask again.
  internal static uint Hash(string sword,string shield,string armor=""){
   uint h=2166136261u;foreach(var c in (sword??"")+"|"+(shield??"")+"|"+(armor??"")){h^=c;h*=16777619u;}
   return h==0?1u:h;
  }
 }
 // Looks clients can lay over the item's own materials.
 internal static class ShadeLooks {
  internal const string Steel="",Dark="dark",Shadow="shadow";
  internal static bool TryParse(string text,out string look){
   var q=(text??"").Trim().ToLowerInvariant();look=null;
   if(q==""||q=="steel"||q=="normal"||q=="none"||q=="own"){look=Steel;return true;}
   if(q=="dark"||q=="darksteel"||q=="black"){look=Dark;return true;}
   if(q=="shadow"||q=="spectral"||q=="ghost"){look=Shadow;return true;}
   return false;
  }
 }
}

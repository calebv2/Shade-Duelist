using System;
using System.IO;
using Alta.Customization;

namespace ShadeDuelistMod {
 // A packed native cosmetic stream copied from a player. The Shade wears his
 // challenger's outfit (as a shadow), or one saved for his post.
 internal sealed class ShadeOutfit {
  internal int Bytes {get;private set;}
  internal uint[] Data {get;private set;}
  internal static ShadeOutfit Create(int bytes,uint[] data){
   if(bytes<=0||bytes>4096||data==null)return null;
   int words=(bytes+3)/4;if(words>data.Length)return null;
   var copy=new uint[words];Array.Copy(data,copy,words);
   return new ShadeOutfit{Bytes=bytes,Data=copy};
  }
  internal static ShadeOutfit FromPlayer(Player player){
   try{
    if(player==null||player.Customization==null||player.Customization.Cosmetics==null)return null;
    int bytes;uint[] data;CustomizationWrapperSerializer.Save(player.Customization.Cosmetics,out bytes,out data);
    return Create(bytes,data);
   }catch(Exception e){Core.Warn("SHADE_OUTFIT_COPY_FAILED "+e.Message);return null;}
  }
  internal static ShadeOutfit Default(){return Create(4,new uint[]{0});}
 }

 internal static class ShadeFiles {
  internal static string Folder {get{return Path.GetFullPath(Path.Combine("UserData","ShadeDuelist"));}}
  internal static void WriteAtomic(string path,string text){
   Directory.CreateDirectory(Path.GetDirectoryName(path));
   string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
   try{
    File.WriteAllText(temp,text);
    if(File.Exists(path))File.Replace(temp,path,path+".bak");else File.Move(temp,path);
   }finally{try{if(File.Exists(temp))File.Delete(temp);}catch{}}
  }
 }
}

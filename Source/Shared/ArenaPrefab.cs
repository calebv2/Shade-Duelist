using System;
using System.Collections.Generic;
using Alta.Networking;
using ATT.Saving;
using MelonLoader;
using SyncLib.Items;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ShadeDuelistMod
{
    // ATT owns a single network root per physical building. A catalogue preview
    // never receives a NetworkEntity.Initialize call and has no trial behaviour.
    internal static class ArenaPrefab
    {
        internal const string Name="Hearthring";
        internal static NetworkPrefab Prefab;
        internal static readonly List<ArenaAnchor> Loaded=new List<ArenaAnchor>();
#if SERVER
        const bool Server=true;
#else
        const bool Server=false;
#endif
        internal static void Install()
        {
            NetworkPrefabRegistry.RegisterPrefabs+=OnRegister;
            Core.Instance.HarmonyInstance.Patch(HarmonyLib.AccessTools.DeclaredMethod(typeof(NetworkEntity),nameof(NetworkEntity.Initialize)),
                postfix:new HarmonyLib.HarmonyMethod(typeof(ArenaPrefab),nameof(Attach)));
        }
        internal static void Uninstall(){NetworkPrefabRegistry.RegisterPrefabs-=OnRegister;}
        static void OnRegister()
        {
            try
            {
                if(NetworkSceneManager.IsServer!=Server)return;
                var p=Register(Core.Instance);
                if(p)Core.Log("HEARTHRING_REGISTERED name="+p.name+" hash="+p.Hash+" spawnable="+p.CanBeSpawnedThroughCommand);
                else Core.Warn("HEARTHRING_UNAVAILABLE Check server and client ShadeDuelist versions.");
            }
            catch(Exception e){Core.Warn("HEARTHRING_REGISTRATION_FAILED "+e);}
        }
        internal static NetworkPrefab Register(MelonMod mod)
        {
            if(Prefab && PrefabManager.GetPrefab(Prefab.Hash)==Prefab)return Prefab;
            var staging=new GameObject("Hearthring template");
            staging.SetActive(false);
            Object.DontDestroyOnLoad(staging);
            try
            {
                var root=new GameObject(Name);
                root.transform.SetParent(staging.transform,false);
                ArenaHall.AddShell(root.transform);
                var registered=mod.RegisterCustomPrefab(root,Name);
                if(!registered){Object.Destroy(staging);return null;}
                registered.SaveMode=SaveMode.Base;
                if(!registered.CanBeSpawnedThroughCommand||registered.Hash==0||!root.GetComponent<NetworkEntity>())
                    throw new InvalidOperationException("Hearthring is not an ATT spawnable entity.");
                return Prefab=registered;
            }
            catch{Object.Destroy(staging);throw;}
        }
        internal static void Attach(NetworkEntity __instance)
        {
            if(!Prefab||!__instance||!__instance.IsInitialized||!__instance.Prefab||
               __instance.Prefab.Hash!=Prefab.Hash||__instance.PrefabRoot!=__instance||
               NetworkSceneManager.IsServer!=Server||__instance.GetComponent<ArenaAnchor>())return;
            try
            {
                var anchor=__instance.gameObject.AddComponent<ArenaAnchor>();
                anchor.Entity=__instance;
                anchor.Hall=new ArenaHall(__instance.transform);
                Loaded.Add(anchor);
            }
            catch(Exception e){Core.Warn("HEARTHRING_ATTACH_FAILED "+e);}
        }
    }
    internal sealed class ArenaAnchor:MonoBehaviour
    {
        internal NetworkEntity Entity;
        internal ArenaHall Hall;
        internal bool Usable => this&&Entity&&Entity.IsInitialized&&!Entity.IsBeingDestroyed&&Hall!=null&&Hall.Root&&isActiveAndEnabled;
        void OnDestroy(){ArenaPrefab.Loaded.Remove(this);}
    }
}
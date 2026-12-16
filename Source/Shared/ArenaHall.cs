using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using Hearthring;
using UnityEngine;
using Object=UnityEngine.Object;

namespace ShadeDuelistMod
{
    internal sealed class ArenaHall
    {
        internal const string Prefix="SHADE_ARENA_V2|";
        internal const string Hello="c4a0b049";   // 0.4.9: difficulty board (0.4.0: viewing booths and new moves)
        internal static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        internal GameObject Root;
        internal ArenaController Gates;
        internal GameObject[] LevelRows;
        static GameObject template;
        static AssetBundle pack;
        internal static void Load()
        {
            if(template)return;
            if(!pack)
            {
                using(var stream=typeof(ArenaHall).Assembly.GetManifestResourceStream("Hearthring.Bundle"))
                {
                    if(stream==null)throw new InvalidDataException("Missing hall bundle.");
                    var bytes=new byte[stream.Length];
                    using(var reader=new BinaryReader(stream))bytes=reader.ReadBytes(bytes.Length);
                    pack=AssetBundle.LoadFromMemory(bytes);
                }
            }
            if(!pack)throw new InvalidDataException("Cannot load the Hearthring bundle.");
            template=pack.LoadAsset<GameObject>("assets/hearthringnative.prefab");
            if(!template||template.activeSelf)throw new InvalidDataException("Invalid Hearthring template.");
        }
        static ArenaController.LiftGate Leaf(Transform root,string name)
        {
            var leaf=root.Find("Gates/"+name+"/Solid lift door");
            if(!leaf||!leaf.GetComponent<BoxCollider>())throw new InvalidDataException("Missing gate "+name);
            return new ArenaController.LiftGate{leaf=leaf};
        }
        // ATT excludes Default from its standing and teleport masks, and
        // SmoothLocomotion bodies pass through it. Only touch the hall solids.
        static void SetStructuralLayers(GameObject shell)
        {
            int ground=LayerMask.NameToLayer("Ground"),wall=LayerMask.NameToLayer("Wall");
            if(ground<0||wall<0)throw new InvalidDataException("ATT Ground or Wall layer unavailable.");
            foreach(var box in shell.GetComponentsInChildren<BoxCollider>(true))
            {
                if(box.isTrigger)continue;
                bool floor=box.name=="Foundation"||box.name.StartsWith("Floor ",StringComparison.Ordinal);
                box.gameObject.layer=floor?ground:wall;
                // No way out over the top: ATT lets a player grip and climb any solid unless it says otherwise.
                if(!floor&&!box.GetComponent<NonClimbable>())box.gameObject.AddComponent<NonClimbable>();
            }
        }
        internal static void AddShell(Transform parent)
        {
            Load();
            var shell=Object.Instantiate(template,parent,false);
            shell.name="Interior";
            shell.transform.localPosition=Vector3.zero;
            shell.transform.localRotation=Quaternion.identity;
            shell.transform.localScale=Vector3.one;
            SetStructuralLayers(shell);
            shell.SetActive(true);
        }
        internal ArenaHall(Transform owner)
        {
            var interior=owner.Find("Interior");
            if(!interior)throw new InvalidDataException("Missing hall interior.");
            Root=interior.gameObject;
            // Prepare gate references before ArenaController.Awake runs.
            Root.SetActive(false);
            try
            {
                // Reassert the same mapping on native clones and restored entities.
                SetStructuralLayers(Root);
                var t=Root.transform;
                var a=t.Find("Anchors");
                var g=Gates=Root.AddComponent<ArenaController>();
                g.manualTick=true;
                g.outer=Leaf(t,"01 Entrance");
                g.inner=Leaf(t,"02 Ring");
                g.exit=Leaf(t,"03 Exit");
                g.portalDoor=a.Find("PortalDoor");g.playerStart=a.Find("PlayerStart");
                g.fighterSpawn=a.Find("FighterSpawn");g.teleporterSocket=a.Find("TeleporterSocket");
                g.leftChest=a.Find("LootChestLeft");g.rightChest=a.Find("LootChestRight");
#if CLIENT
                Root.AddComponent<ArenaAcoustics>();
                LevelRows=ArenaBoard.Add(t);
#else
                foreach(var r in Root.GetComponentsInChildren<Renderer>(true))r.enabled=false;
                foreach(var l in Root.GetComponentsInChildren<Light>(true))l.enabled=false;
#endif
            }
            finally {Root.SetActive(true);}
        }
    }
}
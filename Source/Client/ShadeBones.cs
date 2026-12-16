using System;
using System.Collections.Generic;
using Alta.Networking;
using UnityEngine;

namespace ShadeDuelistMod
{
    internal static class ShadeBones
    {
        internal static string Name(Transform bone)
        {
            if (bone == null) return string.Empty;
            var entity = bone.GetComponent<NetworkEntity>();
            string name = entity != null && !string.IsNullOrEmpty(entity.OriginalName) ? entity.OriginalName : bone.name;
            int prefix = name.IndexOf(" - ", StringComparison.Ordinal);
            if (prefix >= 0) name = name.Substring(prefix + 3);
            return name.Replace("(Clone)", "").Trim();
        }

        internal static Transform Find(IDictionary<string, Transform> bones, string name)
        {
            Transform result;
            return bones.TryGetValue(name, out result) ? result : null;
        }
    }
}

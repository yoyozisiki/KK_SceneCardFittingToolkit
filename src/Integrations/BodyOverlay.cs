using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace KKPEHeightLock
{
    // KSOX 将纹身合成到身体底图，ME 的 Copy Edits 不含这一层。
    internal static class BodyOverlay
    {
        private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        internal static byte[] Read(ChaControl cha) => Transfer(cha, null);
        internal static void Apply(ChaControl cha, byte[] data)
        {
            if (data != null) Transfer(cha, data);
        }

        private static byte[] Transfer(ChaControl cha, byte[] data)
        {
            try
            {
                var ctrl = cha?.GetComponents<MonoBehaviour>().FirstOrDefault(x => x && x.GetType().FullName == "KoiSkinOverlayX.KoiSkinOverlayController");
                if (!ctrl) return null;
                var type = ctrl.GetType();
                if (!(bool)type.GetProperty("EnableInStudioSkin", Members).GetValue(ctrl, null)) return null;
                var set = type.GetMethod("SetOverlayTex", Members);
                var key = Enum.Parse(set.GetParameters()[1].ParameterType, "BodyOver");
                var storage = type.GetProperty("OverlayStorage", Members).GetValue(ctrl, null);
                var ids = (IDictionary)storage.GetType().GetMethod("GetCurrentOverlayTextures", Members).Invoke(storage, null);
                byte[] current = null;
                if (ids != null && ids.Contains(key))
                {
                    var textures = storage.GetType().GetField("_textureStorage", Members).GetValue(storage);
                    var holders = (IDictionary)textures.GetType().GetField("_data", Members).GetValue(textures);
                    var holder = holders[ids[key]];
                    if (holder != null) current = (byte[])holder.GetType().GetProperty("Data", Members).GetValue(holder, null);
                }
                if (data == null) return current?.Length > 0 ? current : null;
                if (current == null || !current.SequenceEqual(data)) set.Invoke(ctrl, new object[] { data, key });
                return data;
            }
            catch (Exception e)
            {
                AutoExport.Log("BodyOver: " + e.GetBaseException().Message);
                return null;
            }
        }
    }
}

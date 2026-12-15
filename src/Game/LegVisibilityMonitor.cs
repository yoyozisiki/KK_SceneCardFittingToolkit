using System;
using UnityEngine;

namespace KKPEHeightLock
{
    // Timeline 可能只切换树节点可见性，角色 GameObject 本身保持激活。
    internal sealed class LegVisibilityMonitor : MonoBehaviour
    {
        private Studio.OCIChar _owner;
        private bool _shown;
        private int _retry;

        internal void Bind(Studio.OCIChar owner)
        {
            _owner = owner;
            _shown = Visible();
            _retry = 0;
        }

        private bool Visible() => _owner.charInfo.visibleAll && (_owner.treeNodeObject?.visible ?? true);

        private void OnDisable() { _shown = false; }

        private void LateUpdate()
        {
            if (_owner == null || _owner.charInfo == null) return;
            bool visible = Visible();
            if (visible && !_shown) _retry = 4;
            _shown = visible;
            if (!visible || _retry <= 0) return;
            if (--_retry != 3 && _retry != 0) return;
            try { SceneTools.MatchLegSkin(_owner.charInfo); }
            catch (Exception e) { AutoExport.Log("[鞋腿] 重新显示后同步失败：" + e.Message); }
        }
    }
}

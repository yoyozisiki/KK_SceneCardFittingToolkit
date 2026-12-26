using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace KKPEHeightLock
{
    /// <summary>在录制或保存前刷新 BP 的目标绑定。</summary>
    internal static partial class BpAutoTarget
    {
        /// <summary>下拉里的 "Off"。</summary>
        internal const int Off = 0;

        /// <summary>下拉第二项。Off 时统一改成它，也是切回时的目标项。</summary>
        internal const int SecondOption = 1;

        private const string NcGuid = "com.joan6694.illusionplugins.nodesconstraints";

        private static bool _resolved;
        private static Type _type;
        private static PropertyInfo _pTarget;
        private static MethodInfo _mInit;
        private static MethodInfo _mCheck;
        private static MethodInfo _mSave;
        private static MethodInfo _mReleaseFk;
        private static FieldInfo _fValid;
        private static FieldInfo _fAgent;
        private static FieldInfo _fEntryName;
        private static FieldInfo _fBaseLen;
        private static object _ncPlugin;
        private static bool _ncWarned;
        private static bool _noBpWarned;

        internal static bool Available { get { Resolve(); return _type != null && _pTarget != null; } }

        private static void Resolve()
        {
            if (_resolved) return;
            _resolved = true;
            try
            {
                _type = AccessTools.TypeByName("Core_BetterPenetration.BetterPenetrationController");
                if (_type == null) return;

                const BindingFlags inst = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                _pTarget = _type.GetProperty("DanAutoTarget", inst);
                _mInit = _type.GetMethod("InitializeDanAgent", inst);
                _mCheck = _type.GetMethod("CheckAutoTarget", inst);
                _mSave = _type.GetMethod("OnCardBeingSaved", inst);
                _mReleaseFk = _type.GetMethod("ReleaseDanBonesFromFK", inst, null, Type.EmptyTypes, null);
                _fValid = _type.GetField("danTargetsValid", inst);
                _fAgent = _type.GetField("danAgent", inst);
                _fEntryName = _type.GetField("danEntryParentName", inst);
                if (_fAgent != null)
                {
                    var agentType = _fAgent.FieldType;
                    _fBaseLen = agentType != null ? agentType.GetField("m_baseDanLength", inst) : null;
                }

                if (_pTarget == null || _mInit == null || _mCheck == null)
                {
                    KKPEHeightLockPlugin.Log.LogWarning("[BP] 控制器字段/方法对不上 → 自动刷新跳过");
                    _type = null;
                }
            }
            catch (Exception e)
            {
                _type = null;
                KKPEHeightLockPlugin.Log.LogWarning("[BP] 反射初始化失败：" + e.Message);
            }
        }

        /// <summary>
        /// 只为没有场景定位约束的角色刷新目标。
        /// </summary>
        internal static IEnumerator RefreshCo()
        {
            Resolve();
            if (!Available) yield break;

            int males = 0, turnedOn = 0, rebound = 0, noBones = 0, saved = 0;
            UnityEngine.Object[] objs = null;
            try { objs = Resources.FindObjectsOfTypeAll(_type); }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("[BP] 取控制器失败：" + e.Message);
                yield break;
            }
            if (objs == null) yield break;

            for (int i = 0; i < objs.Length; i++)
            {
                var comp = objs[i] as Component;
                if (comp == null) continue;
                var go = comp.gameObject;
                if (go == null || !go.scene.IsValid()) continue;       // 只认场景里的角色

                ChaControl cc = null;
                try { cc = comp.GetComponent<ChaControl>() ?? comp.GetComponentInParent<ChaControl>(); }
                catch (Exception) { }
                if (cc == null || cc.sex != 0) continue;               // 0 = male

                males++;
                string name = cc.name;

                // 在初始化和释放 FK 之前检查。作者可能用道具或时间轴驱动目标。
                if (HasSceneTarget(cc))
                {
                    KKPEHeightLockPlugin.Log.LogMessage("[BP] " + name + " 保留原场景定位约束，跳过自动重绑");
                    continue;
                }

                bool valid = false, agentReady = false;
                int before = Off;
                try
                {
                    valid = _fValid == null || (bool)_fValid.GetValue(comp);
                    if (!valid) _mInit.Invoke(comp, null);             // 先拿到两根目标子骨
                    agentReady = _fAgent != null && _fAgent.GetValue(comp) != null;
                    before = agentReady ? (int)_pTarget.GetValue(comp, null) : Off;
                }
                catch (Exception e)
                {
                    KKPEHeightLockPlugin.Log.LogWarning("[BP] male " + name + " 初始化失败：" + e.Message);
                    continue;
                }

                if (!agentReady)
                {
                    noBones++;
                    KKPEHeightLockPlugin.Log.LogMessage("[BP] male " + name
                        + "：初始化后仍没有目标子骨（非 BP 部件）→ 跳过");
                    continue;
                }

                int desired = before == Off ? SecondOption : before;
                if (before == Off) turnedOn++;

                if (_mReleaseFk != null)
                {
                    try { _mReleaseFk.Invoke(comp, null); } catch (Exception) { }
                }

                // 只尝试期望的目标。切到其他模式再切回时，缺失目标骨会留下错误的约束。
                SafeSetTarget(comp, desired);
                bool checkedOk = InvokeCheck(comp);
                if (checkedOk) rebound++;

                yield return null;
                yield return null;

                int after = SafeGetTarget(comp);
                string bound = null;
                try { bound = _fEntryName != null ? _fEntryName.GetValue(comp) as string : null; }
                catch (Exception) { }

                bool persisted = PersistToCard(comp);
                if (persisted) saved++;

                KKPEHeightLockPlugin.Log.LogMessage("[BP] male " + name
                    + "：初始化 " + (valid ? "已就绪" : "→完成")
                    + "，Auto-Target " + before + "→" + after
                    + "，目标 " + (string.IsNullOrEmpty(bound) ? "未绑定（附近没找到目标骨）" : bound)
                    + "，写回卡数据 " + (persisted ? "是" : "否"));
            }

            if (noBones > 0 && !_noBpWarned)
            {
                _noBpWarned = true;
                KKPEHeightLockPlugin.Log.LogMessage("[BP] 本次有 " + noBones
                    + " 个 male 用的不是 BP 部件，这些不改数值");
            }

            if (males > 0)
                KKPEHeightLockPlugin.Log.LogMessage("[BP] Auto-Target 刷新完成："
                    + males + " 个 male，Off→第二项 " + turnedOn + " 个，重绑 " + rebound
                    + " 个，写回卡数据 " + saved + " 个");
        }

        private static bool HasSceneTarget(ChaControl owner)
        {
            var nc = NcPlugin();
            if (nc == null) return false;
            try
            {
                var field = AccessTools.Field(nc.GetType(), "_constraints");
                if (!(field?.GetValue(nc) is IList constraints)) return true;
                foreach (var constraint in constraints)
                {
                    if (constraint == null) continue;
                    var type = constraint.GetType();
                    var child = AccessTools.Field(type, "childTransform")?.GetValue(constraint) as Transform;
                    if (!child || (child.name != "k_f_dan_entry" && child.name != "k_f_dan_end")) continue;
                    if (child.GetComponentInParent<ChaControl>() != owner) continue;
                    // 禁用的约束也可能在播放中被 Timeline 打开。
                    var parent = AccessTools.Field(type, "parentTransform")?.GetValue(constraint) as Transform;
                    if (parent) return true;
                }
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("[BP] 检查定位约束失败，保留现状：" + e.Message);
                return true;
            }
            return false;
        }

        private static void SafeSetTarget(object controller, int value)
        {
            try { _pTarget.SetValue(controller, value, null); }
            catch (Exception e) { KKPEHeightLockPlugin.Log.LogWarning("[BP] 写 Auto-Target 失败：" + e.Message); }
        }

        private static int SafeGetTarget(object controller)
        {
            try { return (int)_pTarget.GetValue(controller, null); }
            catch (Exception) { return Off; }
        }

        /// <summary>把当前值写回角色卡扩展数据 —— BP 自己存卡时走的就是这个方法。</summary>
        private static bool PersistToCard(object controller)
        {
            if (_mSave == null) return false;
            try
            {
                _mSave.Invoke(controller, new object[] { KKAPI.GameMode.Studio });
                return true;
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("[BP] 写回卡数据失败：" + e.Message);
                return false;
            }
        }

        private static bool InvokeCheck(object controller)
        {
            object nc = NcPlugin();
            if (nc == null) return false;

            // CheckAutoTarget 只认「距尖端 < 2 × 基础长度」的目标（几厘米），姿态刚开始时
            // 基本够不着 → 它挑不到目标就直接 return，什么都不绑。临时放大基础长度，
            // 让它接受最近的那个目标，调用完立刻还原。
            object agent = null;
            float savedLen = 0f;
            bool widened = false;
            try
            {
                if (_fBaseLen != null && _fAgent != null)
                {
                    agent = _fAgent.GetValue(controller);
                    if (agent != null)
                    {
                        savedLen = (float)_fBaseLen.GetValue(agent);
                        _fBaseLen.SetValue(agent, 100f);
                        widened = true;
                    }
                }
            }
            catch (Exception) { widened = false; }

            try
            {
                _mCheck.Invoke(controller, new object[] { nc });
                return true;
            }
            catch (Exception e)
            {
                KKPEHeightLockPlugin.Log.LogWarning("[BP] CheckAutoTarget 调用失败：" + e.Message);
                return false;
            }
            finally
            {
                if (widened)
                {
                    try { _fBaseLen.SetValue(agent, savedLen); } catch (Exception) { }
                }
            }
        }

        /// <summary>BP 的 CheckAutoTarget 要节点约束插件实例；拿不到就只改数值，不重建绑定。</summary>
        private static object NcPlugin()
        {
            if (_ncPlugin != null) return _ncPlugin;
            try
            {
                foreach (var kv in BepInEx.Bootstrap.Chainloader.PluginInfos)
                {
                    if (kv.Key != NcGuid) continue;
                    if (kv.Value != null) _ncPlugin = kv.Value.Instance;
                    break;
                }
            }
            catch (Exception) { }

            if (_ncPlugin == null && !_ncWarned)
            {
                _ncWarned = true;
                KKPEHeightLockPlugin.Log.LogWarning(
                    "[BP] 节点约束（NodesConstraints）不可用 → 只改 Auto-Target 数值，不重建绑定");
            }
            return _ncPlugin;
        }
    }
}

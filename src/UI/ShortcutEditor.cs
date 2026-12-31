using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;
using Binding = BepInEx.Configuration.ConfigEntry<BepInEx.Configuration.KeyboardShortcut>;

namespace KKPEHeightLock
{
    internal static class ShortcutEditor
    {
        static readonly KeyCode[] Keys = (KeyCode[])Enum.GetValues(typeof(KeyCode));
        static readonly KeyCode[] Mods = { KeyCode.LeftControl, KeyCode.RightControl,
            KeyCode.LeftShift, KeyCode.RightShift, KeyCode.LeftAlt, KeyCode.RightAlt };
        static Binding target;
        static int capturedFrame = -1;
        internal static string Notice { get; private set; }
        internal static bool Editing(Binding key) => key == target;
        static bool Folder(Binding key) => key == Cfg.SceneFolderKey || key == Cfg.CardFolderKey;

        internal static void Begin(Binding key)
        {
            GUI.FocusControl(null);
            target = key;
            Notice = Folder(key) ? "请按 Ctrl、Shift 或 Alt，保留鼠标左键" : "请按新键位，Esc 取消";
        }

        internal static void Cancel()
        {
            target = null;
            Notice = null;
        }

        // Update 先捕获并跳过本帧快捷键派发，IMGUI 再吞掉对应的按键事件。
        internal static bool Capture()
        {
            if (target == null) return false;
            if (!AutoExportPanel.Visible || AutoExport.Running || MaterialDialog.Visible || !Application.isFocused)
            {
                Cancel();
                return false;
            }
            if (!Input.anyKeyDown) return true;
            capturedFrame = Time.frameCount;
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(0))
            {
                Cancel();
                return true;
            }
            if (Folder(target))
            {
                foreach (var mod in Mods)
                    if (Input.GetKeyDown(mod))
                    {
                        Assign(target, new KeyboardShortcut(KeyCode.Mouse0, GenericModifier(mod)));
                        break;
                    }
                return true;
            }
            foreach (var key in Keys)
            {
                if (key == KeyCode.None || key >= KeyCode.Mouse0 || Array.IndexOf(Mods, key) >= 0 ||
                    key == KeyCode.LeftWindows || key == KeyCode.RightWindows ||
                    key == KeyCode.LeftCommand || key == KeyCode.RightCommand || !Input.GetKeyDown(key)) continue;
                var held = Array.FindAll(Mods, mod => Input.GetKey(mod));
                if (Scope(target) == 4) held = Array.ConvertAll(held, GenericModifier);
                Assign(target, new KeyboardShortcut(key, held));
                break;
            }
            return true;
        }

        internal static void ConsumeEvent()
        {
            var e = Event.current;
            if ((target != null || capturedFrame == Time.frameCount) && e.isKey) e.Use();
        }

        // IMGUI 事件不区分左右修饰键，材质窗口和目录操作使用通用键位。
        static KeyCode GenericModifier(KeyCode key)
        {
            if (key == KeyCode.RightControl) return KeyCode.LeftControl;
            if (key == KeyCode.RightShift) return KeyCode.LeftShift;
            if (key == KeyCode.RightAlt) return KeyCode.LeftAlt;
            return key;
        }

        // 同一按键可在互斥的场景浏览、导出、材质窗口中复用。
        static int Scope(Binding key)
        {
            if (key == Cfg.MaterialCloseKey || key == Cfg.MaterialPasteKey) return 4;
            if (key == Cfg.PauseKey) return 2;
            if (key == Cfg.ToggleKey || key == Cfg.ReplaceKey) return 3;
            return 1;
        }

        internal static void Assign(Binding key, KeyboardShortcut value)
        {
            if (!Folder(key))
            {
                foreach (var other in new[] { Cfg.PrevSceneKey, Cfg.NextSceneKey, Cfg.OverwriteSceneKey,
                    Cfg.ToggleKey, Cfg.ReplaceKey, Cfg.CancelQueueKey, Cfg.PauseKey, Cfg.MaterialCloseKey, Cfg.MaterialPasteKey })
                {
                    if (other == key || (Scope(other) & Scope(key)) == 0 || other.Value.MainKey != value.MainKey) continue;
                    if (new HashSet<KeyCode>(other.Value.Modifiers).SetEquals(value.Modifiers))
                    {
                        target = key;
                        Notice = "键位已占用，请换一个键或按 Esc 取消";
                        return;
                    }
                }
            }
            key.Value = value;
            Cancel();
        }

        internal static string Label(Binding key)
        {
            var value = key.Value;
            string text = "";
            foreach (var mod in value.Modifiers)
                text += ModifierName(mod) + " + ";
            return text + (value.MainKey == KeyCode.Mouse0 ? L10n.T("左键") :
                value.MainKey == KeyCode.Escape ? "Esc" : value.MainKey.ToString().Replace("Alpha", ""));
        }

        static string ModifierName(KeyCode mod)
        {
            switch (mod)
            {
                case KeyCode.LeftControl: return "Ctrl";
                case KeyCode.RightControl: return "RCtrl";
                case KeyCode.LeftAlt: return "Alt";
                case KeyCode.RightAlt: return "RAlt";
                case KeyCode.LeftShift: return "Shift";
                case KeyCode.RightShift: return "RShift";
                default: return mod.ToString();
            }
        }

        internal static bool Matches(Event e, Binding key)
        {
            var value = key.Value;
            if (value.MainKey == KeyCode.Mouse0 ? e.type != EventType.MouseDown || e.button != 0 :
                e.type != EventType.KeyDown || e.keyCode != value.MainKey) return false;
            bool ctrl = false, shift = false, alt = false;
            foreach (var mod in value.Modifiers)
            {
                if (mod == KeyCode.LeftControl || mod == KeyCode.RightControl) ctrl = true;
                if (mod == KeyCode.LeftShift || mod == KeyCode.RightShift) shift = true;
                if (mod == KeyCode.LeftAlt || mod == KeyCode.RightAlt) alt = true;
            }
            return ctrl == (e.control || e.command) && shift == e.shift && alt == e.alt;
        }
    }
}

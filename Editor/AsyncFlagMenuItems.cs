#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using ZeffStudio.Framework.Common;
#if UNITY_2023_1_OR_NEWER
using UnityEditor.Build;
#endif

namespace ZeffStudio.Framework.Editor
{
    /// <summary>
    /// Editor menu helpers for toggling the <c>ZEFF_UNITASK</c> and <c>ZEFF_DISABLE_UNITASK</c>
    /// scripting define symbols on the active build target.
    /// </summary>
    public static class AsyncFlagMenuItems
    {
        [MenuItem("Tools/Zeff Studio/Async Flag/Toggle ZEFF_UNITASK")]
        public static void ToggleUniTaskFlag()
        {
            ToggleSymbol(AsyncBackendInfo.UniTaskDefineSymbol);
        }

        [MenuItem("Tools/Zeff Studio/Async Flag/Toggle ZEFF_DISABLE_UNITASK")]
        public static void ToggleDisableUniTaskFlag()
        {
            ToggleSymbol(AsyncBackendInfo.DisableUniTaskDefineSymbol);
        }

        private static void ToggleSymbol(string symbol)
        {
            BuildTargetGroup group = EditorUserBuildSettings.selectedBuildTargetGroup;
            if (group == BuildTargetGroup.Unknown)
            {
                group = BuildPipeline.GetBuildTargetGroup(EditorUserBuildSettings.activeBuildTarget);
            }

#if UNITY_2023_1_OR_NEWER
            NamedBuildTarget namedTarget = NamedBuildTarget.FromBuildTargetGroup(group);
            string raw = PlayerSettings.GetScriptingDefineSymbols(namedTarget);
#else
            string raw = PlayerSettings.GetScriptingDefineSymbolsForGroup(group);
#endif
            var symbols = new List<string>(
                raw.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));

            bool enabled;
            if (symbols.Contains(symbol))
            {
                symbols.RemoveAll(s => string.Equals(s, symbol, StringComparison.Ordinal));
                enabled = false;
            }
            else
            {
                symbols.Add(symbol);
                enabled = true;
            }

            string updated = string.Join(";", symbols);
#if UNITY_2023_1_OR_NEWER
            PlayerSettings.SetScriptingDefineSymbols(namedTarget, updated);
#else
            PlayerSettings.SetScriptingDefineSymbolsForGroup(group, updated);
#endif
            Debug.Log($"[Zeff.Editor] Scripting define '{symbol}' is now {(enabled ? "ENABLED" : "DISABLED")} for {group}.");
        }
    }
}
#endif

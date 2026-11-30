using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Rewired;
using UnityEngine;

namespace DDVPadFix
{
    [BepInPlugin("ddv.padfix", "DDV Pad Fix", "0.2.0")]
    public class Plugin : BasePlugin
    {
        internal static ManualLogSource L;
        public override void Load()
        {
            L = Log;
            AddComponent<PadFixBehaviour>();
            L.LogInfo("DDV Pad Fix loaded - will list joysticks and give only the real/ViGEm pad to player 0 (Steam pads removed)");
        }
    }

    public class PadFixBehaviour : MonoBehaviour
    {
        public PadFixBehaviour(IntPtr p) : base(p) { }

        float next;
        string lastSig = "";
        readonly Dictionary<int, float> lastPressLog = new Dictionary<int, float>();

        void Update()
        {
            try
            {
                if (!ReInput.isReady) return;
                var ctrls = ReInput.controllers;
                int n = ctrls.joystickCount;

                // Log which joystick a press comes from (max once per second per joystick)
                for (int i = 0; i < n; i++)
                {
                    var j = ctrls.Joysticks[i];
                    if (j == null) continue;
                    if (j.GetAnyButtonDown() && Time.unscaledTime - (lastPressLog.TryGetValue(j.id, out float t0) ? t0 : -9f) > 1f)
                    {
                        {
                            lastPressLog[j.id] = Time.unscaledTime;
                            Plugin.L.LogInfo($"Button press seen on joystick id {j.id} '{j.name}' (hw '{j.hardwareName}')");
                        }
                    }
                }

                if (Time.unscaledTime < next) return;
                next = Time.unscaledTime + 2f;

                var p0 = ReInput.players.GetPlayer(0);
                if (p0 == null) return;

                int added = 0;
                var sig = new System.Text.StringBuilder();
                for (int i = 0; i < n; i++)
                {
                    var j = ctrls.Joysticks[i];
                    if (j == null) continue;
                    bool steamPad = (j.name ?? "").Contains("Steam") || (j.hardwareName ?? "").Contains("Steam");
                    if (steamPad)
                    {
                        // Fake Steam pads from the Steam Frame: take them away from every player
                        int pc = ReInput.players.playerCount;
                        for (int k = -1; k < pc; k++)
                        {
                            var pl = k < 0 ? ReInput.players.GetSystemPlayer() : ReInput.players.GetPlayer(k);
                            if (pl != null && pl.controllers.ContainsController(j)) { pl.controllers.RemoveController(j); added++; }
                        }
                    }
                    else if (!p0.controllers.ContainsController(j))
                    {
                        p0.controllers.AddController(j, true);
                        added++;
                    }
                    sig.Append(j.id).Append(':').Append(j.name).Append(';');
                }
                if (!p0.controllers.hasKeyboard) { p0.controllers.hasKeyboard = true; added++; }
                if (!p0.controllers.hasMouse) { p0.controllers.hasMouse = true; added++; }

                string s = sig.ToString();
                if (s != lastSig || added > 0)
                {
                    lastSig = s;
                    Plugin.L.LogInfo($"Joysticks: {n}, added to player 0 now: {added}, player 0 has {p0.controllers.joystickCount} joysticks, keyboard {p0.controllers.hasKeyboard}, mouse {p0.controllers.hasMouse}");
                    for (int i = 0; i < n; i++)
                    {
                        var j = ctrls.Joysticks[i];
                        if (j == null) continue;
                        Plugin.L.LogInfo($"  joystick id {j.id} '{j.name}' hw '{j.hardwareName}' guid {j.deviceInstanceGuid} enabled {j.enabled}");
                    }
                }
            }
            catch (Exception e)
            {
                if (Time.unscaledTime > next) { Plugin.L.LogWarning("PadFix: " + e.Message); next = Time.unscaledTime + 5f; }
            }
        }
    }
}

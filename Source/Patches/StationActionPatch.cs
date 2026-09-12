using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UBOAT.Game.Scene.Characters;
using UBOAT.Game.Scene.Characters.Actions;
using UBOAT.Game.Scene.Characters.Activators;
using UBOAT.Game.Scene.Items;
using UnityEngine;
using CharacterActionInfo = UBOAT.Game.Scene.Characters.Skills.CharacterActionInfo;
using Activator = UBOAT.Game.Scene.Characters.Activators.Activator;

namespace EnigmaMod.Patches
{
    /// <summary>
    /// Injects the "Энигма" entry into the radio room's action list.
    ///
    /// The character orders menu (CharacterSwitchListItemUI.CreateActionsList)
    /// reads the 3-argument overload
    /// <c>Activator.GetActionInfos(character, context, isPlayerOrder)</c>.
    /// This postfix appends our action to that list for the radio room,
    /// identified by the activator's associated equipment being the ship radio.
    ///
    /// Registered explicitly from EnigmaMod.OnLoaded because GetActionInfos is
    /// overloaded and the mod's attribute scanner resolves by name only.
    /// </summary>
    internal static class StationActionPatch
    {
        private const string LogTag = "[EnigmaMod] StationActionPatch";
        private static bool loggedAdd;

        internal static void GetActionInfosPostfix(
            Activator __instance, PlayableCharacter character, ActionContext context, bool isPlayerOrder,
            List<CharacterActionInfo> __result)
        {
            try
            {
                if (__instance == null || __result == null)
                    return;
                if (!(__instance.AssociatedEquipment is PlayerShipRadio))
                    return;
                if (__result.Any(i => i.ActionTemplate is global::EnigmaMod.Actions.EnigmaStationAction))
                    return;

                var action = new global::EnigmaMod.Actions.EnigmaStationAction();
                var state = action.GetState(__instance, character, false, isPlayerOrder, context).ActionState;
                __result.Add(new CharacterActionInfo(action, state));
                if (!loggedAdd)
                {
                    loggedAdd = true;
                    Debug.Log($"{LogTag}: added Enigma action to '{__instance.name}' (state={state}, ctx={context})");
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"{LogTag}.GetActionInfosPostfix failed: {e.Message}");
            }
        }
    }
}

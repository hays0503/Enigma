using Cysharp.Threading.Tasks;
using UBOAT.Game.Core;
using UBOAT.Game.Scene.Characters;
using UBOAT.Game.Scene.Characters.Actions;
using UBOAT.Game.Scene.Characters.Activators;
using UnityEngine;

namespace EnigmaMod.Actions
{
    /// <summary>
    /// Station action offered in the radio room at the Enigma machine.
    /// Starting the action opens the Enigma workspace; stopping it (leaving
    /// the post) closes the workspace again. Injected into the radio room's
    /// action list by <see cref="EnigmaMod.Patches.StationActionPatch"/>.
    /// </summary>
    public sealed class EnigmaStationAction : CharacterAction
    {
        public EnigmaStationAction()
        {
        }

        // The game duplicates actions via Duplicate(Activator), which needs a
        // copy constructor of this exact signature.
        public EnigmaStationAction(EnigmaStationAction source, Activator activator)
            : base(source, activator)
        {
        }

        public override bool ShowInTabMenuForActivator(Activator activator)
        {
            return true;
        }

        public override LocalizedString GetLocalizedName(
            Activator activator, PlayableCharacter character, ActionActivationContext activationContext)
        {
            return LocalizedString.CreateUnlocalized(Localization.GetEnigmaStationLabel());
        }

        public override string GetLocalizationKeyword(Activator activator, PlayableCharacter character)
        {
            return "enigma_station";
        }

        public override string GetLocalizedDescription(Activator activator, PlayableCharacter character)
        {
            return Localization.GetEnigmaStationLabel();
        }

        public override ActionStateData GetState(
            Activator activator, PlayableCharacter character, bool fillDetails, bool isPlayerOrder, ActionContext actionContext)
        {
            return new ActionStateData(ActionState.Enabled);
        }

        public override UniTask<bool> OnPreStart(PlayableCharacter character)
        {
            Debug.Log($"[EnigmaMod] EnigmaStationAction.OnPreStart (clicked) char='{character?.Name}'");
            return base.OnPreStart(character);
        }

        protected override void StartCharacter(PlayableCharacter character)
        {
            Debug.Log("[EnigmaMod] EnigmaStationAction.StartCharacter -> OpenStation()");
            global::EnigmaMod.UI.EnigmaUiBootstrap.OpenStation();
        }

        protected override void StopCharacter(PlayableCharacter character)
        {
            Debug.Log("[EnigmaMod] EnigmaStationAction.StopCharacter -> CloseStation()");
            global::EnigmaMod.UI.EnigmaUiBootstrap.CloseStation();
        }
    }
}

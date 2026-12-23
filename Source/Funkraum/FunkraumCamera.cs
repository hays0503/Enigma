using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DWS.Common.InjectionFramework;
using UBOAT.Game.Core.Input;
using UBOAT.Game.Core.Time;
using UBOAT.Game.Scene.Camera;
using UBOAT.Game.Scene.Entities;
using UBOAT.Mods.EnigmaM4;
using UnityEngine;
using UnityEngine.EventSystems;
using Object = UnityEngine.Object;

namespace EnigmaMod.UI
{
    internal sealed partial class FunkraumEnigma
    {
        private void UpdateCasePose()
        {
            if (machine == null)
            {
                RestoreWallPanel();
                radioNav.ReleaseDesk();
                return;
            }
            if (caseRequested && !CaseReady)
            {
                caseTravel = Mathf.MoveTowards(caseTravel, 1f, Time.unscaledDeltaTime / .65f);
                ApplyCasePose();
            }
            UpdateCameraFocus();
        }

        private static readonly Vector3 WorkEye = new Vector3(0f, .550f, .038f);
        private static readonly Quaternion WorkAngle = Quaternion.Euler(80f, 180f, 0f);
        private Vector3 deskEye = WorkEye;
        private Quaternion deskAngle = WorkAngle;

        private void UpdateCameraFocus()
        {
            if (caseFocus == null || room == null || machine == null) return;
            Vector3 desired;
            bool bayOpen = IsOpen(machine.rotorCoverPivot) || machine.IsSpindleRaised;
            int mode = BoardOpen || (patch != null && patch.IsHoldingPlug) ? 3
                : bayOpen && BoxOpen ? 5
                : bayOpen ? 2
                : BoxOpen ? 4 : 1;
            switch (mode)
            {
                case 2: desired = new Vector3(.025f, .148f, -.062f); break; // Rotor bay + spindle
                case 3: desired = new Vector3(0f, .052f, .138f); break;     // Steckerbrett front face
                case 4: desired = new Vector3(.095f, .112f, -.018f); break; // Walzenkasten + machine
                case 5: desired = new Vector3(.078f, .135f, -.052f); break; // Rotor bay + Walzenkasten together
                default: desired = new Vector3(0f, .108f, -.018f); break;   // Keyboard + lampboard + windows
            }
            float blend = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 9f);
            focusOffset = Vector3.Lerp(focusOffset, desired, blend);
            caseFocus.position = room.TransformPoint(caseWorkPosition + caseWorkRotation * focusOffset);
            if (!SeatedAtEnigma())
            {
                RestoreWallPanel();
                radioNav.ReleaseDesk();
                return;
            }

            HideWallPanel();
            // Eye and sight line are relative to the case, independent of hull heading.
            Vector3 eye = WorkEye;
            Quaternion facing = WorkAngle;
            if (mode == 3)
            {
                eye = new Vector3(0f,.265f,.52f);
                facing = Quaternion.LookRotation(desired - eye);
            }
            else if (mode == 2 || mode == 4 || mode == 5)
            {
                // Keep the horizon parallel to the rows of keys when leaning sideways.
                eye = mode == 2 ? new Vector3(.025f,.47f,.016f)
                    : mode == 5 ? new Vector3(.090f,.535f,.032f)
                    : new Vector3(.135f,.55f,.075f);
                facing = Quaternion.LookRotation(new Vector3(0f, desired.y - eye.y, desired.z - eye.z));
            }
            deskEye = Vector3.Lerp(deskEye, eye, blend);
            deskAngle = Quaternion.Slerp(deskAngle, facing, blend);
            Quaternion view = room.rotation * caseWorkRotation * deskAngle;
            Vector3 origin = room.TransformPoint(caseWorkPosition + caseWorkRotation * deskEye);
            radioNav.FollowDesk(origin - view * Vector3.forward * .075f, view,
                Mathf.SmoothStep(0f, 1f, caseTravel));
        }

        private void ApplyCasePose()
        {
            if(machine==null)return;
            // Rotate the closed case on the shelf first; pull it along the shelf only after it faces the player.
            float turn=Mathf.SmoothStep(0f,1f,Mathf.Clamp01(caseTravel/.46f));
            float pull=Mathf.SmoothStep(0f,1f,Mathf.Clamp01((caseTravel-.46f)/.54f));
            machine.transform.localRotation=Quaternion.Slerp(caseParkedRotation,caseWorkRotation,turn);
            machine.transform.localPosition=Vector3.Lerp(caseParkedPosition,caseWorkPosition,pull);
            if (serviceBox != null) PlaceDeskTools();
            if(caseFocus!=null)caseFocus.position=room.TransformPoint(caseWorkPosition+caseWorkRotation*focusOffset);
        }

        private void ResetCaseForLoad()
        {
            RestoreWallPanel();
            caseRequested=false;caseTravel=0f;
            radioNav.ReleaseDesk();
            if(machine==null||room==null)return;
            if(patch!=null)patch.CancelPatch();
            machine.ResetCase();
            pressedKey = '\0';
            releaseAt = lampOffAt = 0f;
            LastOutput = null;
            if (markings != null) markings.SetLit('\0');
            if (powerLead != null) powerLead.enabled = false;
            SnapWheelBoxClosed();
            if (interaction != null) interaction.ResetDoorAnimation();
            ApplyCasePose();
        }
    }
}

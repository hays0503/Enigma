using UnityEngine;

namespace EnigmaMod.UI
{
    /// <summary>
    /// Where the Enigma case sits on each boat's stock radio desk (extracted from
    /// FunkraumEnigma). One row per desk mesh; all coordinates are in the
    /// radio-room frame, measured on the stock tabletop opposite its second stool.
    /// A boat type without a row gets no Enigma desk.
    /// </summary>
    internal sealed class RadioDeskLayout
    {
        private const string StoolName = "Stool (1)";
        /// <summary>The stool may sit up to 5 cm off its measured place.</summary>
        private const float StoolToleranceSq = .0025f;

        /// <summary>Desk mesh: under the radio room, or under its parent.</summary>
        private readonly string deskPath;
        private readonly bool deskUnderParent;
        private readonly Vector3 stoolAnchor;
        /// <summary>Height in the desk mesh above which its separate pieces are the boat's things on the top.</summary>
        private readonly float clutterAbove;
        internal readonly Vector3 PortfolioRest;
        internal readonly Vector3 Slot1Rest, Slot2Rest;
        internal readonly Vector3 BoxOffset;
        internal readonly float BoxYaw;
        internal readonly Quaternion SheetRotation;
        /// <summary>Colour of the paper under this boat's desk lamp: Type II's is close and burns the
        /// print out, Type VII's leaves it in the dark.</summary>
        internal readonly Color PaperTint;
        /// <summary>The share of a tint that suits paper lying on the desk: the lamp is on it there,
        /// so only the darkening half applies.</summary>
        internal static Color OnDesk(Color tint) => new Color(Mathf.Min(tint.r, 1f), Mathf.Min(tint.g, 1f), Mathf.Min(tint.b, 1f), tint.a);
        internal readonly Vector3 CaseParked, CaseWork, SheetRest, KeySlip;
        internal readonly Quaternion CaseParkedRotation, CaseWorkRotation;
        internal readonly bool BayFillLight;

        private RadioDeskLayout(string deskPath, bool deskUnderParent, Vector3 stoolAnchor,
            Vector3 caseParked, float parkedYaw, Vector3 caseWork, float workYaw, float surfaceY,
            Vector2 sheet, float sheetYaw, Vector2 slip, Vector2 rack, Vector2 slot1, Vector2 slot2,
            Vector3 boxOffset, float boxYaw, Color paperTint, float clutterAbove = float.PositiveInfinity,
            bool bayFillLight = false)
        {
            this.deskPath = deskPath;
            this.deskUnderParent = deskUnderParent;
            this.stoolAnchor = stoolAnchor;
            CaseParked = caseParked;
            CaseWork = caseWork;
            CaseParkedRotation = Quaternion.Euler(0f, parkedYaw, 0f);
            CaseWorkRotation = Quaternion.Euler(0f, workYaw, 0f);
            BoxOffset = boxOffset;
            BoxYaw = boxYaw;
            PaperTint = paperTint;
            this.clutterAbove = clutterAbove;
            BayFillLight = bayFillLight;
            // Desk accessories use the working case frame, +X to port (left) and +Z toward the stool.
            Vector3 top = new Vector3(caseWork.x, surfaceY, caseWork.z);
            SheetRest = top + CaseWorkRotation * new Vector3(sheet.x, 0f, sheet.y);
            SheetRotation = CaseWorkRotation * Quaternion.Euler(0f, sheetYaw, 0f);
            KeySlip = top + CaseWorkRotation * new Vector3(slip.x, 0f, slip.y);
            PortfolioRest = top + CaseWorkRotation * new Vector3(rack.x, .0004f, rack.y);
            Slot1Rest = top + CaseWorkRotation * new Vector3(slot1.x, .0008f, slot1.y);
            Slot2Rest = top + CaseWorkRotation * new Vector3(slot2.x, .0008f, slot2.y);
        }

        // Type IXA / IXC / IXC40 share one radio desk mesh and radio/stool transforms.
        // Measured 2026-12-21: flat depth Z=[-28..+18] cm, safe HUD X=[+52..-52] cm.
        private static readonly RadioDeskLayout TypeIx = new RadioDeskLayout(
            "Model/Battery Room./Radio Room./Radio Room Desk", true, new Vector3(1.210f, .055f, 7.193f),
            new Vector3(1.602f, .672f, 7.201f), -92f, new Vector3(1.585f, .672f, 7.201f), -89f,
            .673f, new Vector2(.272f, .055f), 0f, new Vector2(-.274f, -.205f),
            new Vector2(-.457f, -.050f), new Vector2(-.274f, -.075f), new Vector2(-.274f, .086f),
            new Vector3(.300f, 0f, -.172f), 0f, Color.white);

        // Measured 2026-12-21: flat depth Z=[-21..+20] cm; blue device occupies X=[+36.5..+60.8], Z=[+4.8..+20].
        // Horizontal Walzenkasten sits against the back wall above the form so its lid never overlaps the paper.
        private static readonly RadioDeskLayout TypeVii = new RadioDeskLayout(
            "Desk (2)", false, new Vector3(1.413f, .055f, 7.211f),
            new Vector3(1.848f, .675f, 7.276f), -86f, new Vector3(1.836f, .675f, 7.276f), -90f,
            .6728f, new Vector2(.265f, .074f), 0f, new Vector2(-.274f, -.175f),
            new Vector2(-.457f, .002f), new Vector2(-.274f, -.072f), new Vector2(-.274f, .084f),
            new Vector3(.300f, 0f, -.138f), 0f, new Color(1.5f, 1.55f, 1.65f),
            bayFillLight: true);

        // Type II has no radio room: the desk is the listening room's.
        // Measured 2026-12-21: flat depth Z=[-26..+16] cm; hydrophone starts at Z>+16.
        // The boat's own briefcase and two books lay where the rotor box belongs: see DeskClutter.
        private static readonly RadioDeskLayout TypeIi = new RadioDeskLayout(
            "Listening Room", false, new Vector3(-1.321f, -2.0504f, -.922f),
            new Vector3(-1.703f, -1.439f, -.922f), 88f, new Vector3(-1.687f, -1.439f, -.922f), 90f,
            -1.4418f, new Vector2(.272f, .035f), 0f, new Vector2(-.274f, -.205f),
            new Vector2(-.457f, -.045f), new Vector2(-.274f, -.075f), new Vector2(-.274f, .083f),
            new Vector3(.300f, 0f, -.172f), 0f, new Color(.74f, .68f, .61f), .31f);

        private static bool IsTypeIi(string scene)
        {
            return scene == "Type IIA Interior" || scene == "Type IID Interior";
        }

        /// <summary>The transform the desk hangs under: the radio room itself, or
        /// on Type II the listening room next to it.</summary>
        internal static Transform ResolveVisualRadio(Transform radio)
        {
            if (radio == null || radio.parent == null) return null;
            if (IsTypeIi(radio.gameObject.scene.name) && radio.name == "Radio Room")
                return radio.parent.Find("Control Room IIA/Listening Room.");
            return radio;
        }

        /// <summary>The layout for this interior, or null when the boat has no
        /// supported radio desk.</summary>
        internal static RadioDeskLayout For(Transform radio)
        {
            string scene = radio.gameObject.scene.name;
            if (scene == "Type IXA Interior" || scene == "Type IXC Interior" || scene == "Type IXC40 Interior")
                return TypeIx;
            if (scene == "Type VIIB Interior" || scene == "Type VIIC Interior" ||
                scene == "Type VIIC41 Interior" || scene == "Type VIIC/41 Interior")
                return TypeVii;
            if (IsTypeIi(scene) && radio.name == "Listening Room.")
                return TypeIi;
            return null;
        }

        /// <summary>Finds the desk mesh and the operator's stool; false when the
        /// interior differs from the measured one (missing desk, moved stool).</summary>
        internal bool TryFind(Transform radio, out MeshRenderer desk, out Transform stool)
        {
            desk = null;
            stool = radio.Find(StoolName);
            Transform root = deskUnderParent ? radio.parent : radio;
            Transform deskNode = root != null ? root.Find(deskPath) : null;
            if (deskNode == null || stool == null || (stool.localPosition - stoolAnchor).sqrMagnitude > StoolToleranceSq)
                return false;
            desk = deskNode.GetComponent<MeshRenderer>();
            return desk != null;
        }

        /// <summary>Takes the boat's own things off the desk, where this layout needs their place.</summary>
        internal void ClearTop(MeshRenderer desk)
        {
            if (!float.IsInfinity(clutterAbove))
                DeskClutter.Clear(desk.GetComponent<MeshFilter>(), piece => piece.center.y > clutterAbove);
        }
    }
}

using System;
using System.Collections.Generic;
using UnityEngine;

namespace EnigmaMod.UI
{
    internal sealed partial class FunkraumEnigma
    {
        // UBOAT's interior camera uses Unity occlusion culling against baked boat data. After save reloads
        // it intermittently culls the mod's dynamic renderers: M3, rotor box and papers vanish while their
        // shadows stay on the desk (VIIB, 2026-12-20). Mod props are never valid occludees, so they opt out.
        // New renderers (spare rotors, plugs, opened pages) are picked up by the periodic sweep.
        private const float OcclusionSweepInterval = 1f;
        private readonly List<Renderer> occlusionSweep = new List<Renderer>();
        private float nextOcclusionSweep;

        // Overhead starboard panels share renderers with other fittings (layer "Hidden Interior").
        // Override only that renderer, only in the Enigma view. Never change the camera mask.
        private MeshRenderer wallPanel;
        private bool wallPanelHiddenByDesk;

        private void BindWallPanel(Transform radio)
        {
            RestoreWallPanel();
            wallPanel = null;
            string scene = radio.gameObject.scene.name;
            string path = null;
            if (scene.StartsWith("Type VII", StringComparison.Ordinal))
                path = "Interior Meshes/Steuerbord 5 (2)";
            else if (scene.StartsWith("Type IX", StringComparison.Ordinal))
                path = "Model/Battery Room./Steuerbord 4./Steuerbord 4";
            if (path == null) return;
            var panel = radio.parent.Find(path);
            if (panel != null && panel.gameObject.layer == LayerMask.NameToLayer("Hidden Interior"))
                wallPanel = panel.GetComponent<MeshRenderer>();
        }

        private void HideWallPanel()
        {
            if (wallPanel == null || wallPanel.forceRenderingOff) return;
            wallPanel.forceRenderingOff = true;
            wallPanelHiddenByDesk = true;
        }

        private void RestoreWallPanel()
        {
            if (!wallPanelHiddenByDesk) return;
            if (wallPanel != null) wallPanel.forceRenderingOff = false;
            wallPanelHiddenByDesk = false;
        }

        private void KeepDeskPropsUnoccluded()
        {
            if (Time.unscaledTime < nextOcclusionSweep) return;
            nextOcclusionSweep = Time.unscaledTime + OcclusionSweepInterval;
            ExemptFromOcclusion(machine != null ? machine.transform : null);
            ExemptFromOcclusion(portfolio != null ? portfolio.transform : null);
            ExemptFromOcclusion(cipherSheet != null ? cipherSheet.transform : null);
            ExemptFromOcclusion(markings != null ? markings.StationaryProps : null);
        }

        private void ExemptFromOcclusion(Transform root)
        {
            if (root == null) return;
            root.GetComponentsInChildren(true, occlusionSweep);
            for (int i = 0; i < occlusionSweep.Count; i++)
                if (occlusionSweep[i].allowOcclusionWhenDynamic) occlusionSweep[i].allowOcclusionWhenDynamic = false;
            occlusionSweep.Clear();
        }
    }
}

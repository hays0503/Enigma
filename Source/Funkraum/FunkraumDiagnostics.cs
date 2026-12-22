using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Text;
using System.Reflection;
using UBOAT.Game.Scene.Camera;
using UnityEngine;
using UnityEngine.Rendering;

namespace EnigmaMod.UI
{
    /// <summary>
    /// On-demand snapshot for the "machine vanishes / renders black" report (VIIB radio room).
    /// Ctrl+F12 writes cameras, every renderer around the desk (state, materials, light probe),
    /// renderers crossing the view ray to the machine, nearby lights and a screenshot.
    /// Nothing runs until the key is pressed.
    /// </summary>
    internal sealed partial class FunkraumEnigma
    {
        private const float DiagRadius = 1.3f;
        private const float DiagLightRadius = 5f;

        private void PollDiagnosticsKey()
        {
            if (!Input.GetKeyDown(KeyCode.F12)) return;
            if (!(Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))) return;
            string folder = null;
            try
            {
                folder = WriteDiagnostics();
                Debug.Log("[EnigmaMod] diagnostics written: " + folder);
                if (machine != null) FunkraumAudio.PlayConfirm(machine);
                global::EnigmaMod.Patches.PatchHelper.ShowNotification(Tr(
                    "Enigma: диагностика сохранена", "Enigma: Diagnose gespeichert", "Enigma: diagnostics saved"));
            }
            catch (Exception e)
            {
                Debug.LogError("[EnigmaMod] diagnostics failed: " + e);
                if (machine != null) FunkraumAudio.PlayReject(machine);
            }
        }

        private string WriteDiagnostics()
        {
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            string folder = Path.Combine(Application.persistentDataPath, "EnigmaDiagnostics", stamp);
            Directory.CreateDirectory(folder);
            StartCoroutine(CaptureDiagnosticFrame(Path.Combine(folder, "screen.png")));

            var sb = new StringBuilder(1 << 18);
            var inv = CultureInfo.InvariantCulture;
            var main = MainCamera.Instance;
            Camera interior = main != null && main.InteriorCamera != null ? main.InteriorCamera.Camera : null;

            sb.AppendLine("# Enigma diagnostics " + stamp);
            sb.AppendLine("frame=" + Time.frameCount + " unscaled=" + Time.unscaledTime.ToString("F2", inv) +
                " version=" + Application.version + " unity=" + Application.unityVersion);
            sb.AppendLine("screen=" + Screen.width + "x" + Screen.height + " mode=" + Screen.fullScreenMode +
                " quality=" + QualitySettings.GetQualityLevel() + " gpu=" + SystemInfo.graphicsDeviceName +
                " api=" + SystemInfo.graphicsDeviceType);
            sb.AppendLine("camMode=" + (main != null ? main.CurrentMode.ToString() : "null") +
                " insideBoat=" + (main != null && main.IsInsideBoat) +
                " seated=" + SeatedAtEnigma() + " operatingCamera=" + (OperatingCamera() != null));
            sb.AppendLine("model=" + MachineModel + " installed=" + (machine != null) +
                " active=" + (machine != null && machine.gameObject.activeInHierarchy) +
                " caseTravel=" + caseTravel.ToString("F3", inv) +
                " lid=" + (machine != null && machine.LidAccessible) +
                " rotors=" + RotorOrder + " positions=" + Positions);
            if (machine != null)
                sb.AppendLine("machine=" + PathOf(machine.transform) + " layer=" + machine.gameObject.layer +
                    " pos=" + V(machine.transform.position) + " scene=" + machine.gameObject.scene.name);
            sb.AppendLine("ambient mode=" + RenderSettings.ambientMode + " sky=" + C(RenderSettings.ambientSkyColor) +
                " intensity=" + RenderSettings.ambientIntensity.ToString("F3", inv) +
                " lightProbes=" + (LightmapSettings.lightProbes != null ? LightmapSettings.lightProbes.count : 0));

            AppendInputState(sb);
            sb.AppendLine().AppendLine("## Cameras");
            foreach (var cam in Camera.allCameras) AppendCamera(sb, cam, inv);
            if (interior != null && !interior.enabled) AppendCamera(sb, interior, inv);

            Vector3 center = machine != null ? machine.transform.position
                : interior != null ? interior.transform.position : Vector3.zero;
            Plane[] frustum = interior != null ? GeometryUtility.CalculateFrustumPlanes(interior) : null;
            var all = FindObjectsOfType<Renderer>(true);

            sb.AppendLine().AppendLine("## Renderers within " + DiagRadius.ToString(inv) + " m of machine (" + all.Length + " scanned)");
            int near = 0;
            foreach (var r in all)
            {
                // Skip scene-wide renderers (map grid lines etc.) whose huge bounds always touch the radius.
                if (r == null || r.bounds.size.sqrMagnitude > 625f || r.bounds.SqrDistance(center) > DiagRadius * DiagRadius) continue;
                near++;
                AppendRenderer(sb, r, interior, frustum, inv, true);
            }
            sb.AppendLine("count=" + near);

            sb.AppendLine().AppendLine("## Renderers crossing the view ray camera -> machine");
            if (interior != null && machine != null)
            {
                Vector3 from = interior.transform.position;
                Vector3 dir = center - from;
                float dist = dir.magnitude;
                var ray = new Ray(from, dir / Mathf.Max(dist, 1e-4f));
                foreach (var r in all)
                {
                    if (r == null || !r.gameObject.activeInHierarchy) continue;
                    if ((interior.cullingMask & (1 << r.gameObject.layer)) == 0) continue;
                    if (r.bounds.SqrDistance(center) <= DiagRadius * DiagRadius && !r.bounds.Contains(from)) continue;
                    if (r.bounds.IntersectRay(ray, out float hit) && hit < dist)
                        AppendRenderer(sb, r, interior, frustum, inv, false);
                }
            }

            sb.AppendLine().AppendLine("## Lights within " + DiagLightRadius.ToString(inv) + " m");
            foreach (var l in FindObjectsOfType<Light>(true))
            {
                if (l == null || (l.type != LightType.Directional &&
                    (l.transform.position - center).sqrMagnitude > DiagLightRadius * DiagLightRadius)) continue;
                sb.Append(PathOf(l.transform)).Append(" active=").Append(l.gameObject.activeInHierarchy)
                    .Append(" enabled=").Append(l.enabled).Append(" type=").Append(l.type)
                    .Append(" intensity=").Append(l.intensity.ToString("F3", inv))
                    .Append(" range=").Append(l.range.ToString("F2", inv)).Append(" color=").Append(C(l.color))
                    .Append(" mask=").Append(l.cullingMask).Append(" mode=").Append(l.renderMode)
                    .Append(" shadows=").Append(l.shadows).Append(" pos=").Append(V(l.transform.position)).AppendLine();
            }

            sb.AppendLine().AppendLine("## Reflection probes within " + DiagLightRadius.ToString(inv) + " m");
            foreach (var p in FindObjectsOfType<ReflectionProbe>(true))
            {
                if (p == null || (p.transform.position - center).sqrMagnitude > DiagLightRadius * DiagLightRadius) continue;
                sb.Append(PathOf(p.transform)).Append(" enabled=").Append(p.isActiveAndEnabled)
                    .Append(" mode=").Append(p.mode).Append(" intensity=").Append(p.intensity.ToString("F3", inv))
                    .Append(" texture=").Append(p.texture != null ? p.texture.name : "null").AppendLine();
            }

            File.WriteAllText(Path.Combine(folder, "report.txt"), sb.ToString(), new UTF8Encoding(false));
            return folder;
        }

        // Everything that can make a desk control stop responding: who blocks the game's input, who
        // keeps the cursor visible, and each gate the Enigma controls check.
        private void AppendInputState(StringBuilder sb)
        {
            sb.AppendLine().AppendLine("## Input state");
            sb.AppendLine("timeScale=" + Time.timeScale + " focused=" + Application.isFocused +
                " cursorLock=" + Cursor.lockState + " cursorVisible=" + Cursor.visible +
                " mouse=" + V(Input.mousePosition) + " lmb=" + Input.GetMouseButton(0) + " rmb=" + Input.GetMouseButton(1));
            var es = UnityEngine.EventSystems.EventSystem.current;
            sb.AppendLine("eventSystem=" + (es != null) + " selected=" + (es != null && es.currentSelectedGameObject != null ? PathOf(es.currentSelectedGameObject.transform) : "-") +
                " overUi=" + (es != null && es.IsPointerOverGameObject()));
            var input = DWS.Common.InjectionFramework.InjectionFramework.Instance != null
                ? DWS.Common.InjectionFramework.InjectionFramework.Instance.GetInstance<UBOAT.Game.Core.Input.GameInput>() : null;
            sb.AppendLine("gameInput blockades: " + Owners(input, "interactivityBlockades") + " deskHolds=" + (blockedInput != null));
            var cursor = DWS.Common.InjectionFramework.InjectionFramework.Instance != null
                ? DWS.Common.InjectionFramework.InjectionFramework.Instance.GetInstance<UBOAT.Game.UI.CursorManager>() : null;
            sb.AppendLine("cursor flags: " + Owners(cursor, "cursorVisibilityFlags") + " hidden=" + (cursor != null && cursor.CursorHidden));
            sb.AppendLine("desk: showSession=" + showSession + " showReception=" + showReception + " keyboardAtMachine=" + keyboardAtMachine +
                " keyBook=" + keyBookOpen + " notebook=" + notebook + " sheetHeld=" + (cipherSheet != null && cipherSheet.Held) +
                " padInHands=" + PadInHands() + " readingBook=" + radioNav.ReadingBook + " writing=" + radioNav.Writing +
                " gameUiBlocks=" + Safe(() => IsGameUiBlockingKeyboard()) + " guideHidden=" + guideHidden +
                " caseRequested=" + caseRequested + " pressedKey=" + (pressedKey == '\0' ? "-" : pressedKey.ToString()));
            if (machine != null)
                sb.AppendLine("machine: canType=" + Safe(() => CanType) + " lid=" + machine.LidAccessible + " coverClosed=" + machine.CoverClosed +
                    " spindleRaised=" + machine.IsSpindleRaised + " spindleReady=" + machine.SpindleReady + " deckSeated=" + machine.DeckSeated +
                    " deckLocked=" + machine.DeckLocked + " lidDetached=" + machine.IsLidDetached + " boxOpen=" + BoxOpen + " boardOpen=" + BoardOpen +
                    " holdingPlug=" + (patch != null && patch.IsHoldingPlug));
            if (reception != null)
                sb.AppendLine("reception: level=" + Level + " started=" + reception.Started + " heard=" + reception.Heard + " translating=" + reception.Translating +
                    " done=" + reception.Done + " group=" + reception.Group + "/" + reception.Groups + " retry=" + retryReception);
            foreach (var seat in FindObjectsOfType<MonoBehaviour>())
            {
                if (seat != null && seat.GetType().FullName == RadioNavigationBridge.NotepadTypeName)
                    sb.AppendLine("notepad " + PathOf(seat.transform) + ": " + Fields(seat, "workingSheet", "sheetNumber", "sheetCount") +
                        Props(seat, "IsFocusedInHands", "IsReadingOrTransitioning", "IsAnimating", "IsRecording", "WritingManualEnigma",
                            "RecordingOtherTraffic", "CanFlipForward", "CanFlipBackward", "CanTearCurrent", "CurrentPageOneBased", "PageCount"));
                if (seat == null || seat.GetType().FullName != RadioNavigationBridge.SeatTypeName) continue;
                sb.AppendLine("seat " + PathOf(seat.transform) + ": " + Fields(seat, "isSeated", "enigmaView", "rmbLooking", "activeDragKind", "yawDeg", "pitchDeg"));
            }
        }

        private static string Safe(Func<bool> read)
        {
            try { return read().ToString(); } catch (Exception e) { return "ERR:" + e.GetType().Name; }
        }

        private static string Owners(object host, string field)
        {
            if (host == null) return "n/a";
            var info = host.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            var items = info == null ? null : info.GetValue(host) as IEnumerable;
            if (items == null) return "unreadable";
            var sb = new StringBuilder();
            int count = 0;
            foreach (var item in items)
            {
                count++;
                var c = item as Component;
                sb.Append(count == 1 ? "" : ", ").Append(item == null ? "null" : item.GetType().Name + (c != null ? "@" + PathOf(c.transform) : ""));
            }
            return count + (count == 0 ? "" : " [" + sb + "]");
        }

        private static string Props(object host, params string[] names)
        {
            var sb = new StringBuilder();
            foreach (var name in names)
            {
                var p = host.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                object v;
                try { v = p == null ? "?" : p.GetValue(host, null); } catch (Exception e) { v = "ERR:" + e.GetType().Name; }
                sb.Append(name).Append('=').Append(Convert.ToString(v, CultureInfo.InvariantCulture)).Append(' ');
            }
            return sb.ToString();
        }

        private static string Fields(object host, params string[] names)
        {
            var sb = new StringBuilder();
            foreach (var name in names)
            {
                var f = host.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                sb.Append(name).Append('=').Append(f == null ? "?" : Convert.ToString(f.GetValue(host), CultureInfo.InvariantCulture)).Append(' ');
            }
            return sb.ToString();
        }

        // ScreenCaptureModule is not referenced by the game's mod compiler: read the back buffer at end of frame.
        private static IEnumerator CaptureDiagnosticFrame(string path)
        {
            yield return new WaitForEndOfFrame();
            var frame = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
            try
            {
                frame.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0, false);
                frame.Apply(false);
                File.WriteAllBytes(path, frame.EncodeToPNG());
            }
            catch (Exception e) { Debug.LogError("[EnigmaMod] diagnostics screenshot failed: " + e.Message); }
            finally { Destroy(frame); }
        }

        private static void AppendCamera(StringBuilder sb, Camera cam, CultureInfo inv)
        {
            if (cam == null) return;
            Matrix4x4 p = cam.projectionMatrix;
            float projNear = Mathf.Abs(p.m22 - 1f) > 1e-6f ? p.m23 / (p.m22 - 1f) : float.NaN;
            sb.Append(PathOf(cam.transform)).Append(" enabled=").Append(cam.isActiveAndEnabled)
                .Append(" depth=").Append(cam.depth.ToString("F1", inv))
                .Append(" near=").Append(cam.nearClipPlane.ToString("F4", inv))
                .Append(" projNear=").Append(projNear.ToString("F4", inv))
                .Append(" far=").Append(cam.farClipPlane.ToString("F1", inv))
                .Append(" fov=").Append(cam.fieldOfView.ToString("F2", inv))
                .Append(" mask=").Append(cam.cullingMask).Append(" occlusion=").Append(cam.useOcclusionCulling)
                .Append(" clear=").Append(cam.clearFlags)
                .Append(" target=").Append(cam.targetTexture != null ? cam.targetTexture.name : "screen")
                .Append(" pos=").Append(V(cam.transform.position)).Append(" fwd=").Append(V(cam.transform.forward))
                .AppendLine();
        }

        private static void AppendRenderer(StringBuilder sb, Renderer r, Camera cam, Plane[] frustum, CultureInfo inv, bool materials)
        {
            Bounds b = r.bounds;
            sb.Append(PathOf(r.transform)).Append(" [").Append(r.GetType().Name).Append(']')
                .Append(" scene=").Append(r.gameObject.scene.name)
                .Append(" layer=").Append(r.gameObject.layer)
                .Append(" active=").Append(r.gameObject.activeInHierarchy)
                .Append(" enabled=").Append(r.enabled)
                .Append(" forceOff=").Append(r.forceRenderingOff)
                .Append(" visible=").Append(r.isVisible)
                .Append(" shadows=").Append(r.shadowCastingMode)
                .Append(" inFrustum=").Append(frustum != null && GeometryUtility.TestPlanesAABB(frustum, b))
                .Append(" camDist=").Append(cam != null ? Mathf.Sqrt(b.SqrDistance(cam.transform.position)).ToString("F3", inv) : "-")
                .Append(" center=").Append(V(b.center)).Append(" size=").Append(V(b.size))
                .Append(" probes=").Append(r.lightProbeUsage).Append('/').Append(r.reflectionProbeUsage)
                .Append(" anchor=").Append(r.probeAnchor != null ? r.probeAnchor.name : "-")
                .Append(" lightmap=").Append(r.lightmapIndex)
                .Append(" rlm=").Append(r.renderingLayerMask)
                .Append(" block=").Append(r.HasPropertyBlock());
            if (r.lightProbeUsage != LightProbeUsage.Off)
            {
                LightProbes.GetInterpolatedProbe(r.probeAnchor != null ? r.probeAnchor.position : b.center, r, out SphericalHarmonicsL2 sh);
                sb.Append(" shDC=").Append(sh[0, 0].ToString("F3", inv)).Append(',')
                    .Append(sh[1, 0].ToString("F3", inv)).Append(',').Append(sh[2, 0].ToString("F3", inv));
            }
            sb.AppendLine();
            if (!materials) return;
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                var m = mats[i];
                sb.Append("    mat[").Append(i).Append("] ");
                if (m == null) { sb.AppendLine("null"); continue; }
                sb.Append(m.name).Append(" shader=").Append(m.shader != null ? m.shader.name : "null")
                    .Append(" supported=").Append(m.shader != null && m.shader.isSupported)
                    .Append(" queue=").Append(m.renderQueue);
                if (m.HasProperty("_Color")) sb.Append(" color=").Append(C(m.GetColor("_Color")));
                if (m.HasProperty("_EmissionColor")) sb.Append(" emission=").Append(C(m.GetColor("_EmissionColor")));
                if (m.HasProperty("_MainTex")) sb.Append(" tex=").Append(m.GetTexture("_MainTex") != null ? m.GetTexture("_MainTex").name : "null");
                var kw = m.shaderKeywords;
                if (kw.Length > 0) sb.Append(" kw=").Append(string.Join("|", kw));
                sb.AppendLine();
            }
        }

        private static string PathOf(Transform t)
        {
            var sb = new StringBuilder(t.name);
            for (var p = t.parent; p != null; p = p.parent) sb.Insert(0, p.name + "/");
            return sb.ToString();
        }

        private static string V(Vector3 v) =>
            string.Format(CultureInfo.InvariantCulture, "{0:F3},{1:F3},{2:F3}", v.x, v.y, v.z);

        private static string C(Color c) =>
            string.Format(CultureInfo.InvariantCulture, "{0:F3},{1:F3},{2:F3},{3:F3}", c.r, c.g, c.b, c.a);

        internal string WrongLetterScreenPoint()
        {
            var cam = OperatingCamera();
            if (cam == null || cipherSheet == null) return "";
            Vector3 sp = cam.WorldToScreenPoint(cipherSheet.WrongLetterWorldPoint());
            return string.Format(CultureInfo.InvariantCulture, "{0:F2},{1:F2},{2:F4}", sp.x, Screen.height - sp.y, sp.z);
        }
    }
}

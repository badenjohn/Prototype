using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace Prototype
{
    /// <summary>
    /// Full-bright for Lethal Company (HDRP).
    ///
    /// Legacy RenderSettings.ambientLight / RenderSettings.fog do nothing here — the game
    /// renders through the High Definition pipeline, where brightness comes from the volume
    /// stack plus LocalVolumetricFog components.
    ///
    /// This does three things:
    ///   1. installs a global Volume that raises post-exposure and disables HDRP fog
    ///   2. puts that Volume on a layer the gameplay camera's volume mask actually accepts,
    ///      which is the usual reason a hand-rolled Volume silently does nothing
    ///   3. disables every LocalVolumetricFog behaviour in the scene, re-checked once a
    ///      second because the game re-enables them on room and ship-phase transitions
    ///
    /// Everything is reversible, including the runtime VolumeProfile asset.
    /// </summary>
    public static class Visuals
    {
        private const float PostExposureEv = 3.0f;
        private const float ContrastBoost = 12f;
        private const float SaturationBoost = 8f;
        private const float RescanInterval = 1f;

        private static GameObject _go;
        private static Volume _volume;
        private static VolumeProfile _profile;
        private static Camera _cam;

        private static int _originalMask = -1;      // -1 = untouched
        private static HDAdditionalCameraData _hdCam;

        private static readonly List<Behaviour> _disabledFog = new List<Behaviour>();
        private static float _nextScan;
        private static bool _on;

        public static void Set(bool on)
        {
            if (on == _on) return;
            _on = on;

            if (on)
            {
                EnsureVolume();
                DisableFog();
                _nextScan = Time.unscaledTime + RescanInterval;
            }
            else
            {
                Disable();
            }
        }

        /// <summary>Per-frame upkeep: camera changes on load, and fog comes back per room.</summary>
        public static void Tick()
        {
            if (!_on) return;
            if (Time.unscaledTime < _nextScan) return;

            _nextScan = Time.unscaledTime + RescanInterval;

            EnsureVolume();      // no-op unless the gameplay camera changed
            DisableFog();
        }

        // ------------------------------------------------------------------

        private static Camera GameplayCamera()
        {
            var player = Features.LocalPlayer;
            if (player != null && player.gameplayCamera != null) return player.gameplayCamera;
            return Camera.main;
        }

        private static void EnsureVolume()
        {
            var cam = GameplayCamera();
            if (cam == null) return;

            // Camera swaps (ship -> facility) invalidate the layer match; rebuild if so.
            if (_volume != null && _cam == cam) return;

            TeardownVolume();

            _cam = cam;

            _go = new GameObject("Prototype_FullBright");
            Object.DontDestroyOnLoad(_go);
            _go.hideFlags = HideFlags.HideAndDontSave;

            _volume = _go.AddComponent<Volume>();
            _volume.isGlobal = true;
            _volume.priority = 1000f;
            _volume.weight = 1f;

            _profile = ScriptableObject.CreateInstance<VolumeProfile>();

            var color = _profile.Add<ColorAdjustments>(true);
            color.active = true;
            color.postExposure.Override(PostExposureEv);
            color.contrast.Override(ContrastBoost);
            color.saturation.Override(SaturationBoost);

            var fog = _profile.Add<Fog>(true);
            fog.active = true;
            fog.enabled.Override(false);

            _volume.profile = _profile;

            MatchCameraVolumeMask(cam);
        }

        /// <summary>
        /// HDRP only evaluates a Volume if the camera's volumeLayerMask includes the
        /// volume's layer. A default GameObject sits on layer 0; if the game masks that
        /// out, the whole volume is invisible to the pipeline and full-bright looks dead.
        /// </summary>
        private static void MatchCameraVolumeMask(Camera cam)
        {
            _hdCam = cam.GetComponent<HDAdditionalCameraData>();
            if (_hdCam == null) return;

            int mask = _hdCam.volumeLayerMask;

            if (mask == 0)
            {
                // Camera accepts nothing — nothing would render volumes at all. Opt in.
                _originalMask = mask;
                _hdCam.volumeLayerMask = 1 << _go.layer;
                Log.Msg("[visuals] camera volume mask was empty; enabled layer 0");
                return;
            }

            int ourLayer = _go.layer;
            if ((mask & (1 << ourLayer)) != 0)
            {
                Log.Msg($"[visuals] volume on layer {ourLayer}, already in camera mask 0x{mask:X}");
                return;
            }

            // Prefer moving our object onto an accepted layer over editing the camera mask.
            for (int i = 0; i < 32; i++)
            {
                if ((mask & (1 << i)) == 0) continue;
                _go.layer = i;
                Log.Msg($"[visuals] volume moved to layer {i} (camera mask 0x{mask:X})");
                return;
            }
        }

        private static void DisableFog()
        {
            var all = Resources.FindObjectsOfTypeAll<Behaviour>();
            if (all == null) return;

            int found = 0;

            foreach (var behaviour in all)
            {
                if (behaviour == null) continue;

                // LocalVolumetricFog lives in the game's HDRP shader assembly, so match on
                // the type name rather than taking a hard reference to it.
                string typeName = behaviour.GetType().Name;
                if (typeName != "LocalVolumetricFog" && typeName != "VolumetricFog") continue;

                // FindObjectsOfTypeAll also walks prefab assets; only touch live scene objects.
                if (!behaviour.gameObject.scene.IsValid()) continue;

                found++;

                if (!behaviour.enabled) continue;
                if (!_disabledFog.Contains(behaviour)) _disabledFog.Add(behaviour);
                behaviour.enabled = false;
            }

            if (found > 0) Log.Msg($"[visuals] fog volumes suppressed ({found})");
        }

        private static void TeardownVolume()
        {
            if (_volume != null) _volume.profile = null;

            if (_go != null) Object.Destroy(_go);
            _go = null;
            _volume = null;

            if (_profile != null) Object.Destroy(_profile);
            _profile = null;

            if (_hdCam != null && _originalMask >= 0)
            {
                _hdCam.volumeLayerMask = _originalMask;
                _originalMask = -1;
            }

            _hdCam = null;
            _cam = null;
        }

        private static void Disable()
        {
            foreach (var behaviour in _disabledFog)
                if (behaviour != null) behaviour.enabled = true;

            _disabledFog.Clear();
            TeardownVolume();
        }

        /// <summary>Called on mod unload — restores fog and drops the volume asset.</summary>
        public static void Shutdown()
        {
            _on = false;
            Disable();
        }
    }
}

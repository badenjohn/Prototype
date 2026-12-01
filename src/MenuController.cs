using System;
using System.Collections.Generic;
using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.InputSystem;   // Lethal Company uses the NEW input system

namespace Prototype
{
    /// <summary>
    /// The drawn IMGUI menu — static royal-blue theme.
    ///
    /// No animated colours, no hue cycling, no runtime texture rebuilds: every gradient is
    /// baked once at first draw. What remains is the HUD chrome — bloom, corner brackets,
    /// scanlines, vignette, a travelling specular sweep, row hairlines and live readouts.
    ///
    /// Texture budget (three, all runtime, all destroyed on unload):
    ///   _texBanner   64x1  edge -> royal -> edge, used for header + footer
    ///   _texBodyGrad  1x64 vertical depth ramp, built once
    ///   _texWhite     1x1  every fill / overlay / border goes through this via GUI.color
    ///
    /// Closed => OnGUI returns before EnsureStyles, so zero draws and zero uploads.
    /// </summary>
    public class MenuController : MonoBehaviour
    {
        // ---- Category state machine ----
        private enum Category { Root, Self, Combat, Vision, Teleport, Players, Troll }
        private Category _category = Category.Root;

        private bool _open;
        private int _index;

        // ---- Layout ----
        private const float Width = 260f;
        private const float RowH = 23f;
        private const float HeaderH = 54f;
        private const float FooterH = 26f;
        private readonly Vector2 _origin = new Vector2(40, 60);

        // ---- Theme ----
        private static class Theme
        {
            public static readonly Color BannerEdge = new Color(0.05f, 0.08f, 0.28f, 1f);
            public static readonly Color BannerMid  = new Color(0.20f, 0.34f, 0.95f, 1f);
            public static readonly Color Accent     = new Color(0.42f, 0.62f, 1f, 1f);
            public static readonly Color AccentDim  = new Color(0.20f, 0.34f, 0.95f, 1f);
            public static readonly Color BodyBg     = new Color(0.04f, 0.045f, 0.065f, 0.90f);
            public static readonly Color TextNormal = new Color(0.94f, 0.95f, 1f, 1f);
            public static readonly Color TextMuted  = new Color(0.68f, 0.70f, 0.78f, 1f);
            public static readonly Color TextOn     = new Color(0.55f, 1f, 0.85f, 1f);
            public static readonly Color TextValue  = new Color(0.55f, 0.75f, 1f, 1f);
            public static readonly Color TitleA     = new Color(0.72f, 0.85f, 1f, 1f);
            public static readonly Color TitleB     = Color.white;
        }

        // ---- Row model ----
        private class Row
        {
            public string Label;
            public Func<bool> IsOn;        // null = not a toggle
            public Func<string> Value;     // optional right-aligned readout
            public Action Activate;
        }

        private readonly List<Row> _rows = new List<Row>();

        // ---- Runtime resources ----
        private Texture2D _texBanner, _texBodyGrad, _texWhite;
        private GUIStyle _title, _item, _itemSel, _footer, _tag, _value, _crumb;

        private readonly Dictionary<char, float> _glyphWidths = new Dictionary<char, float>();
        private float _fps = 60f;

        public static MenuController Instance { get; private set; }

        private void Awake() => Instance = this;

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            DestroyTexture(ref _texBanner);
            DestroyTexture(ref _texBodyGrad);
            DestroyTexture(ref _texWhite);
        }

        private static void DestroyTexture(ref Texture2D tex)
        {
            if (tex == null) return;
            UnityEngine.Object.Destroy(tex);
            tex = null;
        }

        /// <summary>Called by the mod on unload. Statics survive hot-reload without this.</summary>
        public static void ResetInstance() => Instance = null;

        // ==================================================================
        // Resources
        // ==================================================================

        private void EnsureStyles()
        {
            if (_texWhite != null) return;

            _texBanner   = HorizontalGradient(Theme.BannerEdge, Theme.BannerMid);
            _texBodyGrad = VerticalRamp(new Color(1f, 1f, 1f, 0.07f), new Color(0f, 0f, 0f, 0.34f));

            _texWhite = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            _texWhite.SetPixel(0, 0, Color.white);
            _texWhite.Apply(false, false);

            _title = new GUIStyle { alignment = TextAnchor.MiddleCenter, fontSize = 21, fontStyle = FontStyle.Bold };
            _title.normal.textColor = Color.white;

            _item = new GUIStyle { alignment = TextAnchor.MiddleCenter, fontSize = 13, fontStyle = FontStyle.Bold };
            _item.normal.textColor = Theme.TextNormal;

            _itemSel = new GUIStyle(_item);

            _footer = new GUIStyle { alignment = TextAnchor.MiddleLeft, fontSize = 11 };
            _footer.normal.textColor = new Color(1f, 1f, 1f, 0.9f);

            _tag   = new GUIStyle(_footer) { alignment = TextAnchor.MiddleRight };
            _value = new GUIStyle { alignment = TextAnchor.MiddleRight, fontSize = 11, fontStyle = FontStyle.Bold };
            _crumb = new GUIStyle { alignment = TextAnchor.MiddleLeft, fontSize = 10 };
        }

        /// <summary>Horizontal edge -> mid -> edge ramp. Row 0 is the top when drawn by IMGUI.</summary>
        private static Texture2D HorizontalGradient(Color edge, Color mid)
        {
            const int w = 64;
            var t = new Texture2D(w, 1, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            for (int x = 0; x < w; x++)
            {
                float f = Mathf.Abs(x / (w - 1f) - 0.5f) * 2f;   // 0 centre, 1 edges
                t.SetPixel(x, 0, Color.Lerp(mid, edge, f));
            }

            t.Apply(false, false);
            return t;
        }

        private static Texture2D VerticalRamp(Color top, Color bottom)
        {
            const int h = 64;
            var t = new Texture2D(1, h, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            for (int y = 0; y < h; y++)
                t.SetPixel(0, y, Color.Lerp(top, bottom, y / (h - 1f)));

            t.Apply(false, false);
            return t;
        }

        // ==================================================================
        // Input
        // ==================================================================

        private void Update()
        {
            var kb = Keyboard.current;
            if (kb == null) return;

            _fps = Mathf.Lerp(_fps, 1f / Mathf.Max(Time.unscaledDeltaTime, 0.0001f), 0.1f);

            if (kb.f4Key.wasPressedThisFrame) Toggle();
            if (!_open) return;

            if (kb.downArrowKey.wasPressedThisFrame) MoveSelection(1);
            if (kb.upArrowKey.wasPressedThisFrame)   MoveSelection(-1);
            if (kb.enterKey.wasPressedThisFrame || kb.rightArrowKey.wasPressedThisFrame) ActivateSelected();
            if (kb.backspaceKey.wasPressedThisFrame || kb.leftArrowKey.wasPressedThisFrame) Back();
        }

        public bool IsOpen => _open;

        public void Toggle()
        {
            _open = !_open;
            _index = 0;
            if (_open) _category = Category.Root;
            else { Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false; }
        }

        public void MoveSelection(int dir)
        {
            BuildRows();
            if (_rows.Count == 0) return;
            _index = (_index + dir + _rows.Count) % _rows.Count;
        }

        public void ActivateSelected()
        {
            BuildRows();
            if (_rows.Count == 0) return;
            _rows[_index].Activate?.Invoke();
        }

        public void Back()
        {
            if (_category != Category.Root) { _category = Category.Root; _index = 0; }
            else Toggle();
        }

        // ==================================================================
        // Rows
        // ==================================================================

        private void BuildRows()
        {
            _rows.Clear();
            switch (_category)
            {
                case Category.Root:
                    Nav("Self Utilities",  Category.Self);
                    Nav("Combat & Tools",  Category.Combat);
                    Nav("Vision / ESP",    Category.Vision);
                    Nav("Teleports",       Category.Teleport);
                    Nav("Players",         Category.Players);
                    Nav("Troll (Friends)", Category.Troll);
                    break;

                case Category.Self:
                    Toggle("God Mode",         () => Features.GodMode,        () => Features.GodMode = !Features.GodMode);
                    Toggle("Fly / No-Clip",    () => Features.FlyMode,        () => Features.FlyMode = !Features.FlyMode);
                    Toggle("Infinite Stamina", () => Features.InfiniteStamina,() => Features.InfiniteStamina = !Features.InfiniteStamina);
                    Toggle("No Fall Damage",   () => Features.NoFallDamage,   () => Features.NoFallDamage = !Features.NoFallDamage);
                    Toggle("Anti-Weight",      () => Features.AntiWeight,     () => Features.AntiWeight = !Features.AntiWeight);
                    Val("Speed", () => Features.SpeedMultiplier = Mathf.Min(3f, Features.SpeedMultiplier + 0.25f),
                                 () => $"{Features.SpeedMultiplier:0.00}x");
                    Val("Speed reset", () => Features.SpeedMultiplier = 1f,
                                 () => $"{Features.SpeedMultiplier:0.00}x");
                    Val("Fly Speed", () => Features.FlySpeed = Mathf.Min(40f, Features.FlySpeed + 2f),
                                 () => $"{Features.FlySpeed:0}");
                    break;

                case Category.Combat:
                    Toggle("Infinite Battery", () => Features.InfiniteBattery,() => Features.InfiniteBattery = !Features.InfiniteBattery);
                    break;

                case Category.Vision:
                    Toggle("Full Bright", () => Features.FullBright, ToggleFullBright);
                    Toggle("Scrap ESP",  () => Features.ScrapEsp,   () => Features.ScrapEsp = !Features.ScrapEsp);
                    Toggle("Enemy ESP",  () => Features.EnemyEsp,   () => Features.EnemyEsp = !Features.EnemyEsp);
                    Toggle("Crosshair",  () => Features.Crosshair,  () => Features.Crosshair = !Features.Crosshair);
                    break;

                case Category.Teleport:
                    Action("Teleport to Ship",  Teleports.ToShip);
                    Action("Grab Nearby Scrap", Teleports.PullNearbyScrap);
                    break;

                case Category.Players:
                    Val(Features.BringPlayer ? "Mode: them -> me" : "Mode: me -> them",
                        () => Features.BringPlayer = !Features.BringPlayer,
                        () => Features.BringPlayer ? "bring" : "go");
                    AddPlayerRows();
                    break;

                case Category.Troll:
                    Action("Toggle Ship Door",   Troll.ToggleShipDoor);
                    Action("Open Ship Door",     () => Troll.SetShipDoor(false));
                    Action("Close Ship Door",    () => Troll.SetShipDoor(true));
                    Action("Toggle Ship Lights", Troll.ToggleShipLights);
                    Action("Toggle TV",          Troll.ToggleTv);
                    Toggle("Light Strobe",       () => Features.LightStrobe, () => Features.LightStrobe = !Features.LightStrobe);
                    break;
            }
        }

        private void Nav(string label, Category target)
            => _rows.Add(new Row { Label = label, Activate = () => { _category = target; _index = 0; } });

        private void Toggle(string label, Func<bool> isOn, Action act)
            => _rows.Add(new Row { Label = label, IsOn = isOn, Activate = act });

        private void Val(string label, Action act, Func<string> value)
            => _rows.Add(new Row { Label = label, Value = value, Activate = act });

        private void Action(string label, Action act)
            => _rows.Add(new Row { Label = label, Activate = act });

        /// <summary>
        /// One row per other player in the lobby, labelled with their playerUsername and
        /// stamped with live distance. Activating runs whichever direction the mode row is
        /// set to. Rebuilt every frame, so names and distances stay current as people join,
        /// leave or die.
        /// </summary>
        private void AddPlayerRows()
        {
            var sor = StartOfRound.Instance;
            var local = Features.LocalPlayer;

            if (sor == null || sor.allPlayerScripts == null || local == null)
            {
                _rows.Add(new Row { Label = "waiting for lobby" });
                return;
            }

            int shown = 0;

            foreach (var candidate in sor.allPlayerScripts)
            {
                if (candidate == null || candidate == local) continue;

                var target = candidate;          // pin the per-row closure
                string name = PlayerActions.Describe(target);

                if (!target.isPlayerControlled) name += " (out)";
                else if (target.isPlayerDead)   name += " (dead)";

                _rows.Add(new Row
                {
                    Label = name,
                    Value = () =>
                    {
                        var me = Features.LocalPlayer;
                        if (me == null || target == null) return "--";
                        return $"{Vector3.Distance(me.transform.position, target.transform.position):0}m";
                    },
                    Activate = () =>
                    {
                        if (Features.BringPlayer) PlayerActions.Bring(target);
                        else PlayerActions.TeleportTo(target);
                    }
                });

                shown++;
            }

            if (shown == 0)
                _rows.Add(new Row { Label = "no other players" });
        }

        private void ToggleFullBright()
        {
            Features.FullBright = !Features.FullBright;
            RenderSettings.ambientLight = Features.FullBright ? Color.white : new Color(0.1f, 0.1f, 0.1f);
            RenderSettings.fog = !Features.FullBright;
        }

        // ==================================================================
        // Primitives
        // ==================================================================

        private void Fill(Rect r, Color c)
        {
            var prev = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, _texWhite);
            GUI.color = prev;
        }

        private void Border(Rect r, Color c)
        {
            Fill(new Rect(r.x, r.y, r.width, 1f), c);
            Fill(new Rect(r.x, r.yMax - 1f, r.width, 1f), c);
            Fill(new Rect(r.x, r.y, 1f, r.height), c);
            Fill(new Rect(r.xMax - 1f, r.y, 1f, r.height), c);
        }

        /// <summary>Soft bloom: nested translucent rects behind the panel.</summary>
        private void Glow(Rect r, Color c, int layers = 3, float spread = 2f)
        {
            for (int i = layers; i >= 1; i--)
            {
                var g = new Rect(r.x - spread * i, r.y - spread * i,
                                 r.width + spread * 2f * i, r.height + spread * 2f * i);
                var cc = c;
                cc.a = c.a * (0.45f / i);
                Fill(g, cc);
            }
        }

        /// <summary>Four L-shaped HUD brackets pinned to the panel corners.</summary>
        private void CornerBrackets(Rect r, Color c, float len = 14f, float thick = 2f)
        {
            Fill(new Rect(r.x, r.y, len, thick), c);
            Fill(new Rect(r.x, r.y, thick, len), c);

            Fill(new Rect(r.xMax - len, r.y, len, thick), c);
            Fill(new Rect(r.xMax - thick, r.y, thick, len), c);

            Fill(new Rect(r.x, r.yMax - thick, len, thick), c);
            Fill(new Rect(r.x, r.yMax - len, thick, len), c);

            Fill(new Rect(r.xMax - len, r.yMax - thick, len, thick), c);
            Fill(new Rect(r.xMax - thick, r.yMax - len, thick, len), c);
        }

        /// <summary>Horizontal scanlines across a rect. 3px pitch, 1px line.</summary>
        private void Scanlines(Rect r, Color c, float pitch = 3f)
        {
            for (float y = r.y; y < r.yMax; y += pitch)
                Fill(new Rect(r.x, y, r.width, 1f), c);
        }

        /// <summary>
        /// Wordmark drawn glyph by glyph, blending one colour into another across the text.
        /// Centred as a whole using cached glyph advances.
        /// </summary>
        private void GradientText(Rect rect, string text, GUIStyle style, Color from, Color to)
        {
            float total = 0f;
            foreach (char ch in text) total += GlyphWidth(ch, style);

            float x = rect.x + (rect.width - total) * 0.5f;
            int last = Mathf.Max(text.Length - 1, 1);

            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                float w = GlyphWidth(ch, style);

                var shadow = new GUIStyle(style);
                shadow.normal.textColor = new Color(0f, 0f, 0f, 0.6f);
                GUI.Label(new Rect(x + 1f, rect.y + 1f, w, rect.height), ch.ToString(), shadow);

                var glyph = new GUIStyle(style);
                glyph.normal.textColor = Color.Lerp(from, to, i / (float)last);
                GUI.Label(new Rect(x, rect.y, w, rect.height), ch.ToString(), glyph);

                x += w;
            }
        }

        private float GlyphWidth(char ch, GUIStyle style)
        {
            if (_glyphWidths.TryGetValue(ch, out float w)) return w;
            w = style.CalcSize(new GUIContent(ch.ToString())).x;
            _glyphWidths[ch] = w;
            return w;
        }

        // ==================================================================
        // Draw
        // ==================================================================

        private void OnGUI()
        {
            if (!_open) return;
            EnsureStyles();
            BuildRows();

            float bodyH = _rows.Count * RowH + 10f;
            float x = _origin.x, y = _origin.y;

            var headerRect = new Rect(x, y, Width, HeaderH);
            var bodyRect   = new Rect(x, y + HeaderH, Width, bodyH);
            var footerRect = new Rect(x, y + HeaderH + bodyH, Width, FooterH);
            var panelRect  = new Rect(x, y, Width, HeaderH + bodyH + FooterH);

            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 4f);

            // ---- Backdrop: bloom -> shadow -> panel ----
            Glow(panelRect, Theme.Accent);
            Fill(new Rect(x + 4f, y + 5f, Width, panelRect.height), new Color(0f, 0f, 0f, 0.45f));

            // ---- Header ----
            GUI.DrawTexture(headerRect, _texBanner);
            Fill(headerRect, new Color(0f, 0f, 0f, 0.10f));
            Scanlines(headerRect, new Color(0f, 0f, 0f, 0.10f), 4f);

            // Travelling specular sweep.
            float sweepX = Mathf.Repeat(Time.unscaledTime * 0.30f, 1f) * (Width + 60f) - 60f;
            Fill(new Rect(x + sweepX, headerRect.y, 46f, headerRect.height), new Color(1f, 1f, 1f, 0.06f));

            GradientText(new Rect(x, y + 6f, Width, 30f), "PROTOTYPE", _title, Theme.TitleA, Theme.TitleB);

            _crumb.normal.textColor = new Color(1f, 1f, 1f, 0.75f);
            string crumb = _category == Category.Root
                ? "root"
                : $"root / {_category.ToString().ToLowerInvariant()}";
            GUI.Label(new Rect(x + 10f, y + HeaderH - 18f, Width - 20f, 14f), crumb, _crumb);

            OutlineGlow(headerRect);

            // ---- Body ----
            Fill(bodyRect, Theme.BodyBg);
            GUI.color = Color.white;
            GUI.DrawTexture(bodyRect, _texBodyGrad);
            Scanlines(bodyRect, new Color(0f, 0f, 0f, 0.07f), 3f);

            // Accent rail down the left edge, hairline down the right.
            Fill(new Rect(bodyRect.x, bodyRect.y, 2f, bodyRect.height), Theme.Accent);
            Fill(new Rect(bodyRect.x + 2f, bodyRect.y, 1f, bodyRect.height), new Color(0f, 0f, 0f, 0.35f));
            Fill(new Rect(bodyRect.xMax - 1f, bodyRect.y, 1f, bodyRect.height), new Color(1f, 1f, 1f, 0.08f));

            // ---- Rows ----
            for (int i = 0; i < _rows.Count; i++)
            {
                var row = _rows[i];
                var rowRect = new Rect(x, bodyRect.y + 5f + i * RowH, Width, RowH);

                bool isOn = row.IsOn != null && row.IsOn();
                bool selected = i == _index;

                if (selected)
                {
                    Fill(rowRect, Theme.AccentDim);
                    Fill(new Rect(rowRect.x, rowRect.y, 3f, rowRect.height),
                         Color.Lerp(Theme.Accent, Color.white, 0.15f + 0.15f * pulse));
                    Fill(new Rect(rowRect.xMax - 3f, rowRect.y, 3f, rowRect.height),
                         new Color(1f, 1f, 1f, 0.18f + 0.10f * pulse));
                }
                else if (isOn)
                {
                    Fill(rowRect, new Color(0.35f, 1f, 0.85f, 0.07f));
                }

                // Hairline separator between rows.
                Fill(new Rect(x + 8f, rowRect.yMax - 0.5f, Width - 16f, 1f), new Color(1f, 1f, 1f, 0.045f));

                string text = row.IsOn != null ? (isOn ? "[x] " : "[ ] ") + row.Label : row.Label;

                Color textColor = selected
                    ? Color.white
                    : (isOn ? Theme.TextOn
                            : (row.IsOn == null ? Theme.TextNormal : Theme.TextMuted));

                var drawStyle = new GUIStyle(selected ? _itemSel : _item);
                drawStyle.normal.textColor = textColor;
                GUI.Label(rowRect, text, drawStyle);

                // Right-hand status: live value, chevron for nav rows, dot for enabled toggles.
                if (row.Value != null)
                {
                    _value.normal.textColor = selected ? Color.white : Theme.TextValue;
                    GUI.Label(new Rect(rowRect.xMax - 62f, rowRect.y, 54f, rowRect.height), row.Value(), _value);
                }
                else if (row.IsOn == null && row.Activate != null && _category == Category.Root)
                {
                    var chev = new GUIStyle(_tag) { fontSize = 13 };
                    chev.normal.textColor = selected ? Color.white : new Color(1f, 1f, 1f, 0.35f);
                    GUI.Label(new Rect(rowRect.xMax - 24f, rowRect.y, 16f, rowRect.height), ">", chev);
                }
                else if (isOn && !selected)
                {
                    Fill(new Rect(rowRect.xMax - 14f, rowRect.y + rowRect.height * 0.5f - 2f, 4f, 4f),
                         new Color(0.55f, 1f, 0.85f, 0.9f));
                }
            }

            // ---- Footer ----
            GUI.DrawTexture(footerRect, _texBanner);
            Fill(footerRect, new Color(0f, 0f, 0f, 0.42f));
            GUI.Label(new Rect(x + 10f, footerRect.y, Width * 0.5f, FooterH), "By Baden", _footer);

            _tag.normal.textColor = new Color(1f, 1f, 1f, 0.85f);
            GUI.Label(new Rect(x + 10f, footerRect.y, Width - 20f, FooterH), $"{_fps:0} fps", _tag);

            OutlineGlow(footerRect);

            // ---- Frame ----
            Color frame = Theme.Accent; frame.a = 0.55f;
            Border(panelRect, frame);
            CornerBrackets(panelRect, Theme.Accent, 14f, 2f);
            OutlineGlow(panelRect);

            // Selection cursor strip riding the top edge.
            float cursorT = _rows.Count > 1 ? (float)_index / (_rows.Count - 1) : 0f;
            Fill(new Rect(x + 2f + cursorT * (Width - 40f), y - 3f, 36f, 2f), Theme.Accent);

            DrawCrosshair();
        }

        private void OutlineGlow(Rect r)
        {
            Fill(new Rect(r.x, r.y, r.width, 1f), new Color(1f, 1f, 1f, 0.30f));
            Fill(new Rect(r.x, r.yMax - 1f, r.width, 1f), new Color(0f, 0f, 0f, 0.35f));
        }

        private void DrawCrosshair()
        {
            if (!Features.Crosshair) return;

            float cx = Screen.width / 2f, cy = Screen.height / 2f;

            Fill(new Rect(cx - 9f, cy - 1f, 18f, 2f), new Color(0f, 0f, 0f, 0.65f));
            Fill(new Rect(cx - 1f, cy - 9f, 2f, 18f), new Color(0f, 0f, 0f, 0.65f));

            Fill(new Rect(cx - 8f, cy - 0.5f, 16f, 1f), Theme.Accent);
            Fill(new Rect(cx - 0.5f, cy - 8f, 1f, 16f), Theme.Accent);

            Fill(new Rect(cx - 1.5f, cy - 1.5f, 3f, 3f), Color.white);
        }
    }
}

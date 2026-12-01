using System;
using System.Collections.Generic;
using GameNetcodeStuff;
using Unity.Netcode;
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
        private enum Category { Root, Self, Combat, Vision, Teleport, Players, PlayerActions, PlayerAll, Spawn, SpawnEnemy, Troll }
        private Category _category = Category.Root;

        private bool _open;
        private int _index;

        // Player drill-down target, set when a name is activated in the Players list.
        private PlayerControllerB _selected;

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

        /// <summary>Who can actually run a row. Host-gated rows are dimmed on a client.</summary>
        private enum Scope { Any, Host }

        private class Row
        {
            public string Label;
            public Func<bool> IsOn;        // null = not a toggle
            public Func<string> Value;     // optional right-aligned readout
            public Action Activate;
            public Scope Scope = Scope.Any;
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
            switch (_category)
            {
                case Category.Root:
                    Toggle();
                    return;

                case Category.PlayerActions:
                case Category.PlayerAll:
                    _category = Category.Players;
                    _index = 0;
                    return;

                default:
                    _category = Category.Root;
                    _index = 0;
                    return;
            }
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
                    Nav("Vision",          Category.Vision);
                    Nav("Teleports",       Category.Teleport);
                    Nav("Players",         Category.Players);
                    Nav("Spawn Items",     Category.Spawn);
                    Nav("Spawn Enemies",   Category.SpawnEnemy);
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
                    Val("Gravity", () => Features.GravityScale = NextGravity(Features.GravityScale),
                                 () => $"{Features.GravityScale:0.00}x");
                    Action("Heal",     Combat.HealSelf);
                    break;

                case Category.Combat:
                    Toggle("Infinite Battery", () => Features.InfiniteBattery,() => Features.InfiniteBattery = !Features.InfiniteBattery);
                    Toggle("One-Hit Kill",     () => Features.OneHitKill,     () => Features.OneHitKill = !Features.OneHitKill);
                    Action("Kill All Enemies", Combat.KillAllEnemies);
                    Action("Credits +500",     () => Combat.AddCredits(500), Scope.Host);
                    break;

                case Category.Vision:
                    Toggle("Full Bright", () => Features.FullBright, ToggleFullBright);
                    Toggle("Crosshair",  () => Features.Crosshair,  () => Features.Crosshair = !Features.Crosshair);
                    break;

                case Category.Teleport:
                    Action("Teleport to Ship",  Teleports.ToShip);
                    Action("Main Entrance",     Teleports.ToMainEntrance);
                    Action("Grab Nearby Scrap", Teleports.PullNearbyScrap);
                    Action("Magnet All Scrap",  Teleports.PullAllScrap);
                    break;

                case Category.Players:
                    AddPlayerRows();
                    break;

                case Category.PlayerActions:
                    AddPlayerDetailRows();
                    break;

                case Category.PlayerAll:
                    AddPlayerAllRows();
                    break;

                case Category.Spawn:
                    Val("Count",
                        () => Features.SpawnCount = Features.SpawnCount >= 10 ? 1 : Features.SpawnCount + (Features.SpawnCount < 3 ? 2 : 5),
                        () => $"x{Features.SpawnCount}");
                    AddItemRows();
                    break;

                case Category.SpawnEnemy:
                    Val("Count",
                        () => Features.SpawnCount = Features.SpawnCount >= 10 ? 1 : Features.SpawnCount + (Features.SpawnCount < 3 ? 2 : 5),
                        () => $"x{Features.SpawnCount}");
                    AddEnemyRows();
                    break;

                case Category.Troll:
                    Action("Toggle Ship Door",   Troll.ToggleShipDoor);
                    Action("Open Ship Door",     () => Troll.SetShipDoor(false));
                    Action("Close Ship Door",    () => Troll.SetShipDoor(true));
                    Action("Toggle Ship Lights", Troll.ToggleShipLights);
                    Action("Toggle TV",          Troll.ToggleTv);
                    Toggle("Light Strobe",       () => Features.LightStrobe, () => Features.LightStrobe = !Features.LightStrobe);
                    Toggle("Freeze Time",        () => Features.FreezeTime,   () => Features.FreezeTime = !Features.FreezeTime);
                    Action("Eject Players",      Troll.EjectPlayers, Scope.Host);
                    Action("Revive All",         Troll.ReviveAll, Scope.Host);
                    Action("Detonate Mines",     Troll.DetonateAllMines);
                    Action("Turrets Off",        () => Troll.SetTurrets(false));
                    Action("Turrets On",         () => Troll.SetTurrets(true));
                    Action("Leave Early",        Troll.LeaveEarly);
                    Action("Beam Up",            Troll.BeamUp);
                    break;
            }
        }

        private void Nav(string label, Category target)
            => _rows.Add(new Row { Label = label, Activate = () => { _category = target; _index = 0; } });

        private void Toggle(string label, Func<bool> isOn, Action act, Scope scope = Scope.Any)
            => _rows.Add(new Row { Label = label, IsOn = isOn, Activate = act, Scope = scope });

        private void Val(string label, Action act, Func<string> value, Scope scope = Scope.Any)
            => _rows.Add(new Row { Label = label, Value = value, Activate = act, Scope = scope });

        private void Info(string label, string value)
            => _rows.Add(new Row { Label = label, Value = () => value });

        private void Info(string label, Func<string> value)
            => _rows.Add(new Row { Label = label, Value = value });

        private void Action(string label, Action act, Scope scope = Scope.Any)
            => _rows.Add(new Row { Label = label, Activate = act, Scope = scope });

        /// <summary>True when this client is the lobby host (or playing solo).</summary>
        private static bool IsHost
            => NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer;

        /// <summary>One row per inside enemy type available on the current moon.</summary>
        private void AddEnemyRows()
        {
            var catalogue = EnemySpawner.Catalogue();

            if (catalogue.Count == 0)
            {
                _rows.Add(new Row { Label = "no enemy table yet" });
                return;
            }

            for (int i = 0; i < catalogue.Count; i++)
            {
                int index = i;                    // currentLevel.Enemies index
                var entry = catalogue[i];
                _rows.Add(new Row
                {
                    Label = entry.enemyType.enemyName,
                    Value = () => $"p{entry.rarity}",
                    Activate = () => EnemySpawner.Spawn(IndexOfEnemy(entry), Features.SpawnCount),
                    Scope = Scope.Host
                });
            }
        }

        /// <summary>Resolves the live index of a catalogue entry in currentLevel.Enemies.</summary>
        private static int IndexOfEnemy(SpawnableEnemyWithRarity entry)
        {
            var level = RoundManager.Instance != null ? RoundManager.Instance.currentLevel : null;
            if (level == null || level.Enemies == null) return -1;
            return level.Enemies.IndexOf(entry);
        }

        /// <summary>
        /// One row per spawnable item, straight from StartOfRound.allItemsList. The
        /// catalogue is cached and alphabetised in ItemSpawner.Catalogue().
        /// </summary>
        private void AddItemRows()
        {
            var catalogue = ItemSpawner.Catalogue();

            if (catalogue.Count == 0)
            {
                _rows.Add(new Row { Label = "no item table yet" });
                return;
            }

            foreach (var item in catalogue)
            {
                var captured = item;
                _rows.Add(new Row
                {
                    Label = captured.itemName,
                    Value = () => captured.twoHanded ? "2h" : "",
                    Activate = () => ItemSpawner.Spawn(captured, Features.SpawnCount),
                    Scope = Scope.Host
                });
            }
        }

        /// <summary>Friendly path label for the header badge line.</summary>
        private static string CategoryPath(Category c)
        {
            switch (c)
            {
                case Category.Self:          return "self utilities";
                case Category.Combat:        return "combat & tools";
                case Category.Vision:        return "vision";
                case Category.Teleport:      return "teleports";
                case Category.Players:       return "players";
                case Category.PlayerActions: return "players / actions";
                case Category.PlayerAll:     return "players / everyone";
                case Category.Spawn:         return "spawn items";
                case Category.SpawnEnemy:    return "spawn enemies";
                case Category.Troll:         return "troll";
                default:                     return "main menu";
            }
        }

        /// <summary>Gravity presets: 0.25x -> 0.5x -> 1x -> 2x -> moon -> 0.25x.</summary>
        private static float NextGravity(float current)
        {
            if (current <= 0.26f) return 0.5f;
            if (current <= 0.51f) return 1f;
            if (current <= 1.01f) return 2f;
            if (current <= 2.01f) return 0.16f;   // moon
            return 0.25f;
        }

        private static string ModeLabel(PlayerMode mode)
        {
            switch (mode)
            {
                case PlayerMode.Bring: return "them -> me";
                case PlayerMode.Kill:  return "kill";
                default:               return "me -> them";
            }
        }

        private static string ModeTag(PlayerMode mode)
        {
            switch (mode)
            {
                case PlayerMode.Bring: return "bring";
                case PlayerMode.Kill:  return "kill";
                default:               return "go";
            }
        }

        /// <summary>
        /// One row per other player, plus an "Everyone" row that opens the group menu.
        /// Activating a name drills into that player's action list.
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

                var target = candidate;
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
                    Activate = () => { _selected = target; _category = Category.PlayerActions; _index = 0; }
                });

                shown++;
            }

            if (shown == 0)
            {
                _rows.Add(new Row { Label = "no other players" });
                return;
            }

            _rows.Add(new Row
            {
                Label = "Everyone",
                Value = () => $"{shown}",
                Activate = () => { _category = Category.PlayerAll; _index = 0; }
            });
        }

        /// <summary>Actions for the player picked in the list.</summary>
        private void AddPlayerDetailRows()
        {
            var target = _selected;
            if (target == null)
            {
                _rows.Add(new Row { Label = "no player selected" });
                _rows.Add(new Row { Label = "back", Activate = () => { _category = Category.Players; _index = 0; } });
                return;
            }

            Info("name", PlayerActions.Describe(target));
            Info("status", !target.isPlayerControlled ? "out"
                          : target.isPlayerDead ? "dead"
                          : $"{target.health} hp");
            Info("distance", () =>
            {
                var me = Features.LocalPlayer;
                return me == null ? "--" : $"{Vector3.Distance(me.transform.position, target.transform.position):0}m";
            });

            Action("Teleport to them", () => PlayerActions.TeleportTo(target));
            Action("Bring to me",      () => PlayerActions.Bring(target));
            Action("Send to ship",     () => PlayerActions.SendToShip(target));
            Action("Kill",             () => PlayerActions.Kill(target));
            Action("Heal",             () => PlayerActions.Heal(target), Scope.Host);
        }

        /// <summary>Lobby-wide actions.</summary>
        private void AddPlayerAllRows()
        {
            Action("Bring everyone",     PlayerActions.BringAll);
            Action("Send all to ship",   PlayerActions.SendAllToShip);
            Action("Kill everyone",      PlayerActions.KillAll);
            Action("Heal everyone",      PlayerActions.HealAll, Scope.Host);
        }

        private void ToggleFullBright()
        {
            Features.FullBright = !Features.FullBright;
            Visuals.Set(Features.FullBright);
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

            // Scrolling window: the Spawn list is ~40 rows, more than fits on screen.
            const int MaxVisible = 12;
            int total = _rows.Count;
            int visible = Mathf.Min(total, MaxVisible);
            int firstRow = total > visible ? Mathf.Clamp(_index - visible / 2, 0, total - visible) : 0;

            float bodyH = visible * RowH + 10f;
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

            // Role badge replaces the old "root" crumb: what you can do depends on it.
            bool host = IsHost;
            string role = host ? "HOST" : "CLIENT";

            var roleStyle = new GUIStyle(_crumb) { fontStyle = FontStyle.Bold };
            roleStyle.normal.textColor = host
                ? new Color(0.45f, 1f, 0.55f, 1f)
                : new Color(0.55f, 0.80f, 1f, 1f);

            GUI.Label(new Rect(x + 10f, y + HeaderH - 18f, 62f, 14f), role, roleStyle);

            string path = _category == Category.Root ? "main menu" : CategoryPath(_category);
            _crumb.normal.textColor = new Color(1f, 1f, 1f, 0.70f);
            GUI.Label(new Rect(x + 60f, y + HeaderH - 18f, Width - 70f, 14f), $"/ {path}", _crumb);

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
            for (int r = 0; r < visible; r++)
            {
                int i = firstRow + r;
                var row = _rows[i];
                var rowRect = new Rect(x, bodyRect.y + 5f + r * RowH, Width, RowH);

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

                // Host-gated rows are dimmed when we're not the host — visible, still legible.
                bool gated = row.Scope == Scope.Host && !host;

                Color textColor = selected
                    ? Color.white
                    : (isOn ? Theme.TextOn
                            : (row.IsOn == null ? Theme.TextNormal : Theme.TextMuted));

                if (gated)
                {
                    textColor.a *= 0.45f;
                    if (selected) textColor.a = 0.55f;
                }

                var drawStyle = new GUIStyle(selected ? _itemSel : _item);
                drawStyle.normal.textColor = textColor;
                GUI.Label(rowRect, text, drawStyle);

                // Right-hand status: live value, chevron for nav rows, dot for enabled toggles.
                // Host-tagged rows reserve 40px on the right for the scope badge.
                float valueRight = row.Scope == Scope.Host ? 88f : 62f;

                if (row.Value != null)
                {
                    _value.normal.textColor = selected && !gated ? Color.white : Theme.TextValue;
                    GUI.Label(new Rect(rowRect.xMax - valueRight, rowRect.y, 54f, rowRect.height), row.Value(), _value);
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

                // Scope tag: only host-gated rows carry one, so client-safe rows stay quiet.
                if (row.Scope == Scope.Host)
                {
                    var badge = new GUIStyle(_value) { fontSize = 9 };
                    badge.normal.textColor = gated
                        ? new Color(1f, 0.55f, 0.20f, 0.95f)      // needs host, you aren't the host
                        : new Color(0.90f, 0.60f, 1f, 0.50f);     // host-gated, you are the host
                    GUI.Label(new Rect(rowRect.xMax - 40f, rowRect.y, 34f, rowRect.height), "host", badge);
                }
            }

            // Scroll hints when the list overflows the window.
            if (firstRow > 0)
            {
                var up = new GUIStyle(_tag) { fontSize = 10 };
                up.normal.textColor = new Color(1f, 1f, 1f, 0.45f);
                GUI.Label(new Rect(x, bodyRect.y + 1f, Width - 8f, 12f), "^", up);
            }
            if (firstRow + visible < total)
            {
                var down = new GUIStyle(_tag) { fontSize = 10 };
                down.normal.textColor = new Color(1f, 1f, 1f, 0.45f);
                GUI.Label(new Rect(x, bodyRect.yMax - 13f, Width - 8f, 12f), "v", down);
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

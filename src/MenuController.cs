using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;   // Lethal Company uses the NEW input system

namespace Prototype
{
    /// <summary>
    /// The drawn IMGUI menu — modeled on the classic vertical text-list style:
    /// solid royal-blue header banner, translucent dark body, a highlighted selection bar,
    /// and a solid footer banner. Keyboard-driven, enum category state machine.
    ///
    /// When closed it draws nothing and consumes no input, so gameplay is untouched.
    /// </summary>
    public class MenuController : MonoBehaviour
    {
        // ---- Category state machine ----
        private enum Category { Root, Self, Combat, Vision, Teleport, Troll }
        private Category _category = Category.Root;

        private bool _open;
        private int _index;                       // highlighted row in the current category

        // ---- Layout / colors (royal blue + dark translucent grey) ----
        private const float Width = 240f;
        private const float RowH = 22f;
        private const float HeaderH = 46f;
        private const float FooterH = 24f;
        private readonly Vector2 _origin = new Vector2(40, 60);

        private static readonly Color Royal      = new Color(0.13f, 0.22f, 0.78f, 1f);
        private static readonly Color RoyalSel   = new Color(0.20f, 0.34f, 0.95f, 1f);
        private static readonly Color BodyBg     = new Color(0.08f, 0.08f, 0.10f, 0.82f);
        private static readonly Color TextNormal = Color.white;
        private static readonly Color TextOn     = new Color(0.5f, 1f, 0.55f, 1f);

        // A menu row: a label + an action. Toggle rows show [x]/[ ]; nav rows show ">".
        private class Row
        {
            public string Label;
            public Func<bool> IsOn;       // null = not a toggle (nav/action row)
            public Action Activate;       // run on Enter / Right
        }

        // Built fresh per-frame for the active category (simple + always in sync with state).
        private readonly List<Row> _rows = new List<Row>();

        // ---- 1x1 textures for flat colored boxes ----
        private Texture2D _texRoyal, _texRoyalSel, _texBody;
        private GUIStyle _title, _item, _itemSel, _footer;

        private void EnsureStyles()
        {
            if (_texBody != null) return;
            // Banners use a horizontal gradient texture (LethalExplorer style) instead of a
            // flat fill — dark blue -> royal -> dark blue gives the banner a bit of depth.
            _texRoyal = Gradient(new Color(0.07f, 0.12f, 0.45f), Royal);
            _texRoyalSel = Solid(RoyalSel);
            _texBody = Solid(BodyBg);

            _title = new GUIStyle { alignment = TextAnchor.MiddleCenter, fontSize = 20, fontStyle = FontStyle.Bold };
            _title.normal.textColor = Color.white;

            _item = new GUIStyle { alignment = TextAnchor.MiddleCenter, fontSize = 13, fontStyle = FontStyle.Bold };
            _item.normal.textColor = TextNormal;

            _itemSel = new GUIStyle(_item);
            _itemSel.normal.textColor = Color.white;

            _footer = new GUIStyle { alignment = TextAnchor.MiddleLeft, fontSize = 11 };
            _footer.normal.textColor = new Color(1, 1, 1, 0.85f);
        }

        private static Texture2D Solid(Color c)
        {
            var t = new Texture2D(1, 1);
            t.SetPixel(0, 0, c);
            t.Apply();
            return t;
        }

        // Horizontal gradient drawn into a texture: edge -> mid -> edge.
        // Same idea as LethalExplorer's GradAnimated, minus the per-frame UV scroll.
        private static Texture2D Gradient(Color edge, Color mid)
        {
            const int w = 64;
            var t = new Texture2D(w, 1) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            for (int x = 0; x < w; x++)
            {
                float f = Mathf.Abs(x / (w - 1f) - 0.5f) * 2f;   // 0 at center, 1 at edges
                t.SetPixel(x, 0, Color.Lerp(mid, edge, f));
            }
            t.Apply();
            return t;
        }

        // ---- Input (Update, not OnGUI, so closed = zero hooks) ----
        // Read via Keyboard.current (new Input System). Legacy Input.GetKeyDown is dead
        // in Lethal Company — that's why the menu wasn't opening.
        // Singleton, set in Awake.
        public static MenuController Instance { get; private set; }
        private void Awake() => Instance = this;

        // Input lives here now — we proved MenuController.Update runs on the host object,
        // so this is more reliable than the Harmony patch (which only ticks deep in-game).
        private void Update()
        {
            var kb = Keyboard.current;
            if (kb == null) return;

            if (kb.f4Key.wasPressedThisFrame) Toggle();
            if (!_open) return;

            if (kb.downArrowKey.wasPressedThisFrame) MoveSelection(1);
            if (kb.upArrowKey.wasPressedThisFrame)   MoveSelection(-1);
            if (kb.enterKey.wasPressedThisFrame || kb.rightArrowKey.wasPressedThisFrame) ActivateSelected();
            if (kb.backspaceKey.wasPressedThisFrame || kb.leftArrowKey.wasPressedThisFrame) Back();
        }

        public bool IsOpen => _open;

        // ---- Public API: called from the PlayerControllerB.Update postfix ----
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
            else Toggle();   // already at root => close
        }

        // ---- Build the row list for the active category ----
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
                    Nav("Troll (Friends)", Category.Troll);
                    break;

                case Category.Self:
                    Toggle("God Mode",         () => Features.GodMode,        () => Features.GodMode = !Features.GodMode);
                    Toggle("Fly / No-Clip",    () => Features.FlyMode,        () => Features.FlyMode = !Features.FlyMode);
                    Toggle("Infinite Stamina", () => Features.InfiniteStamina,() => Features.InfiniteStamina = !Features.InfiniteStamina);
                    Toggle("No Fall Damage",   () => Features.NoFallDamage,   () => Features.NoFallDamage = !Features.NoFallDamage);
                    Toggle("Anti-Weight",      () => Features.AntiWeight,     () => Features.AntiWeight = !Features.AntiWeight);
                    Action("Speed +0.25",      () => Features.SpeedMultiplier = Mathf.Min(3f, Features.SpeedMultiplier + 0.25f));
                    Action("Speed reset",      () => Features.SpeedMultiplier = 1f);
                    Action("Fly Speed +2",     () => Features.FlySpeed = Mathf.Min(40f, Features.FlySpeed + 2f));
                    break;

                case Category.Combat:
                    Toggle("Infinite Battery", () => Features.InfiniteBattery,() => Features.InfiniteBattery = !Features.InfiniteBattery);
                    // No-reload / no-cooldown patches live in Combat.cs (stubbed) — wire here once implemented.
                    break;

                case Category.Vision:
                    Toggle("Full Bright", () => Features.FullBright, ToggleFullBright);
                    Toggle("Scrap ESP",  () => Features.ScrapEsp,   () => Features.ScrapEsp = !Features.ScrapEsp);
                    Toggle("Enemy ESP",  () => Features.EnemyEsp,   () => Features.EnemyEsp = !Features.EnemyEsp);
                    Toggle("Crosshair",  () => Features.Crosshair,  () => Features.Crosshair = !Features.Crosshair);
                    break;

                case Category.Teleport:
                    Action("Teleport to Ship",   Teleports.ToShip);
                    Action("Grab Nearby Scrap",  Teleports.PullNearbyScrap);
                    break;

                case Category.Troll:
                    // Shared-lobby gags — sanctioned networked interactions. Friends only.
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
            => _rows.Add(new Row { Label = label, IsOn = null, Activate = () => { _category = target; _index = 0; } });

        private void Toggle(string label, Func<bool> isOn, Action act)
            => _rows.Add(new Row { Label = label, IsOn = isOn, Activate = act });

        private void Action(string label, Action act)
            => _rows.Add(new Row { Label = label, IsOn = null, Activate = act });

        private void ToggleFullBright()
        {
            Features.FullBright = !Features.FullBright;
            // Local-only render tweak: lift ambient + kill fog. Reversible.
            RenderSettings.ambientLight = Features.FullBright ? Color.white : new Color(0.1f, 0.1f, 0.1f);
            RenderSettings.fog = !Features.FullBright;
        }

        // ---- Draw ----
        private void OnGUI()
        {
            if (!_open) return;          // closed => no rendering at all
            EnsureStyles();
            BuildRows();

            float bodyH = _rows.Count * RowH + 8;
            float x = _origin.x, y = _origin.y;

            // Header banner
            GUI.DrawTexture(new Rect(x, y, Width, HeaderH), _texRoyal);
            GUI.Label(new Rect(x, y, Width, HeaderH), "PROTOTYPE", _title);
            y += HeaderH;

            // Body
            GUI.DrawTexture(new Rect(x, y, Width, bodyH), _texBody);

            for (int i = 0; i < _rows.Count; i++)
            {
                var r = _rows[i];
                var rect = new Rect(x, y + 4 + i * RowH, Width, RowH);

                if (i == _index)                                   // highlighted selection bar
                    GUI.DrawTexture(rect, _texRoyalSel);

                string text = r.Label;
                if (r.IsOn != null) text = (r.IsOn() ? "[x] " : "[ ] ") + r.Label;
                else if (_category == Category.Root) text += "  >";

                var style = _item;
                if (r.IsOn != null && r.IsOn() && i != _index)
                {
                    style = new GUIStyle(_item);
                    style.normal.textColor = TextOn;
                }
                GUI.Label(rect, text, style);
            }
            y += bodyH;

            // Footer banner
            GUI.DrawTexture(new Rect(x, y, Width, FooterH), _texRoyal);
            GUI.Label(new Rect(x + 10, y, Width - 10, FooterH), "By dvnx", _footer);

            DrawCrosshair();
        }

        private void DrawCrosshair()
        {
            if (!Features.Crosshair) return;
            float cx = Screen.width / 2f, cy = Screen.height / 2f;
            GUI.DrawTexture(new Rect(cx - 1, cy - 6, 2, 12), _texRoyalSel);
            GUI.DrawTexture(new Rect(cx - 6, cy - 1, 12, 2), _texRoyalSel);
        }
    }
}

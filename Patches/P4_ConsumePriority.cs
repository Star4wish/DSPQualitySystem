using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace DSPQualitySystem.Patches
{
    /// <summary>
    /// v0.11.5: generic "prefer the highest quality building item" for the building-item consumption
    /// step. This deliberately does NOT touch blueprint settlement: a hand build or a blueprint paste
    /// consumes the best matching building item the player owns (hand first on ties, then the backpack
    /// grid with the highest exact points per item, lowest grid index on ties) and the new building
    /// inherits the points of the item that actually paid for it.
    ///
    /// The preference only applies inside two short windows: BuildTool_Click.CreatePrebuilds (hand
    /// build) and BuildTool_BlueprintPaste.CreatePrebuilds (blueprint paste). Every other hand,
    /// pickup, insert or storage operation keeps vanilla behaviour.
    /// </summary>
    internal static partial class P4_ConsumePriority
    {
        internal const int DebugLogLimit = 20;
        internal const int EffectiveLogEvery = 200;
        internal const int SourceHand = 0;
        internal const int SourceBackpack = 1;

        internal struct HandState
        {
            public int itemId;
            public int count;
        }

        /// <summary>v0.22.0 (§3.3d): three player-selectable consume priorities.</summary>
        internal enum ConsumeMode
        {
            High = 0,
            Low = 1,
            ZeroOnly = 2
        }

        private static ConsumeMode _mode = ConsumeMode.High;
        private static string _hotkeySpec = "LeftAlt+Q";
        private static KeyCode _hotkeyKey = KeyCode.Q;
        private static bool _hotkeyAlt = true;
        private static bool _hotkeyCtrl;
        private static bool _hotkeyShift;
        private static GameObject _hudRoot;
        private static Text _hudText;
        private static CanvasScaler _hudScaler;
        private static int _hudLayoutHeight;

        private static bool _armed;
        private static bool _warnedInstall;
        private static string _reason;
        private static int _inPaste;
        private static int _inHandBuild;
        private static int _swapping;
        private static long _swapped;
        private static long _bestGridPicks;
        private static long _effective;
        private static long _captured;
        private static int _debugLogs;

        private static bool _valid;
        private static int _itemId;
        private static int _perItemHundredths;
        private static int _source;
        private static int _grid = -1;
        private static int _frame = int.MinValue;

        /// <summary>
        /// v0.17.0: one-frame instant-build window. `PlayerAction_Inspect.GameTick` consumes the
        /// building item itself when the player holds the instant-construct key, outside the hand
        /// build / blueprint paste windows. Our GameTick prefix opens this window for that frame so
        /// the same "highest quality grid first" preference runs there too; the frame number makes it
        /// expire automatically if vanilla bails out before consuming anything.
        /// </summary>
        private static int _instantFrame = int.MinValue;
        private static long _instantWindows;

        internal static bool Armed
        {
            get { return _armed; }
        }

        private static bool PreferEnabled
        {
            get
            {
                try
                {
                    // v0.22.0 (§3.3d): the old preferHighQualityConsume switch now only seeds the
                    // default mode ("auto"); the live choice is _mode (high / low / zero).
                    return QualityConfig.Enabled != null && QualityConfig.Enabled.Value;
                }
                catch (Exception)
                {
                    return false;
                }
            }
        }

        internal static ConsumeMode CurrentMode
        {
            get { return _mode; }
        }

        internal static string CurrentModeName
        {
            get { return ModeKey(_mode); }
        }

        private static string ModeKey(ConsumeMode mode)
        {
            return mode == ConsumeMode.Low ? "low" : mode == ConsumeMode.ZeroOnly ? "zero" : "high";
        }

        private static string ModeDisplayName(ConsumeMode mode)
        {
            return mode == ConsumeMode.Low ? "优先低品" : mode == ConsumeMode.ZeroOnly ? "仅用 0 品" : "优先高品";
        }

        private static void InitializeMode()
        {
            string configured = QualityConfig.ConsumePriorityModeNormalized;
            if (configured == "high")
            {
                _mode = ConsumeMode.High;
            }
            else if (configured == "low")
            {
                _mode = ConsumeMode.Low;
            }
            else if (configured == "zero")
            {
                _mode = ConsumeMode.ZeroOnly;
            }
            else
            {
                // auto: keep the legacy preferHighQualityConsume semantics (false = low).
                _mode = QualityConfig.PreferHighQualityConsume != null
                    && !QualityConfig.PreferHighQualityConsume.Value
                    ? ConsumeMode.Low : ConsumeMode.High;
            }
        }

        private static void InitializeHotkey()
        {
            _hotkeySpec = QualityConfig.ConsumePriorityHotkeyText;
            _hotkeyKey = KeyCode.Q;
            _hotkeyAlt = true;
            _hotkeyCtrl = false;
            _hotkeyShift = false;
            if (string.IsNullOrEmpty(_hotkeySpec))
            {
                return;
            }
            KeyCode key = KeyCode.None;
            string[] parts = _hotkeySpec.Split('+');
            for (int i = 0; i < parts.Length; i++)
            {
                string s = parts[i].Trim();
                if (s.Length == 0)
                {
                    continue;
                }
                string lower = s.ToLowerInvariant();
                if (lower == "alt" || lower == "leftalt" || lower == "rightalt")
                {
                    _hotkeyAlt = true;
                }
                else if (lower == "ctrl" || lower == "control" || lower == "leftctrl" || lower == "rightctrl")
                {
                    _hotkeyCtrl = true;
                }
                else if (lower == "shift" || lower == "leftshift" || lower == "rightshift")
                {
                    _hotkeyShift = true;
                }
                else
                {
                    KeyCode parsed;
                    if (Enum.TryParse<KeyCode>(s, true, out parsed))
                    {
                        key = parsed;
                    }
                }
            }
            if (key != KeyCode.None)
            {
                _hotkeyKey = key;
            }
        }

        private static bool HotkeyPressed()
        {
            try
            {
                if (!Input.GetKeyDown(_hotkeyKey))
                {
                    return false;
                }
                bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
                bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                return alt == _hotkeyAlt && ctrl == _hotkeyCtrl && shift == _hotkeyShift;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void CycleMode()
        {
            _mode = _mode == ConsumeMode.High ? ConsumeMode.Low
                : _mode == ConsumeMode.Low ? ConsumeMode.ZeroOnly : ConsumeMode.High;
            try
            {
                if (QualityConfig.ConsumePriorityMode != null)
                {
                    QualityConfig.ConsumePriorityMode.Value = ModeKey(_mode);
                }
            }
            catch (Exception)
            {
            }
            try
            {
                UIRealtimeTip.Popup("消耗优先级: " + ModeDisplayName(_mode), false, 1);
            }
            catch (Exception)
            {
            }
            P5_ConsumeLog.Info("[QSystem][consume] mode=" + ModeKey(_mode));
        }

        /// <summary>
        /// A loaded, playable game only. The main menu runs a GameMain "menu demo" where
        /// GameMain.data is already non-null, which is why the old `GameMain.data != null` gate
        /// created the badge over the title screen.
        /// </summary>
        private static bool InGame()
        {
            try
            {
                if (GameMain.instance == null || GameMain.instance.isMenuDemo || DSPGame.IsMenuDemo)
                {
                    return false;
                }
                if (!GameMain.isRunning || GameMain.isLoading || GameMain.isEnded)
                {
                    return false;
                }
                if (GameMain.data == null || GameMain.mainPlayer == null)
                {
                    return false;
                }
                UIRoot root = UIRoot.instance;
                return root != null && root.uiGame != null;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void SetHudVisible(bool visible)
        {
            try
            {
                if (_hudRoot != null && _hudRoot.activeSelf != visible)
                {
                    _hudRoot.SetActive(visible);
                }
            }
            catch (Exception)
            {
            }
        }

        /// <summary>
        /// Keep the badge's canvas scale in sync with the game's own UI canvas
        /// (UICanvasScalerHandler scales by uiLayoutHeight, height-matched), so the 64 px top
        /// offset lands in the same place the tech-tree tabs/research-queue use at any resolution.
        /// </summary>
        private static void SyncHudScale()
        {
            if (_hudScaler == null)
            {
                return;
            }
            int height = 1080;
            try
            {
                height = UICanvasScalerHandler.uiLayoutHeight;
            }
            catch (Exception)
            {
            }
            if (height < 480)
            {
                height = 1080;
            }
            if (height == _hudLayoutHeight)
            {
                return;
            }
            _hudLayoutHeight = height;
            _hudScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            _hudScaler.referenceResolution = new Vector2(height, height);
            _hudScaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            _hudScaler.matchWidthOrHeight = 1f;
        }

        /// <summary>v0.22.0 (§3.3d): main-thread per-frame hook from Plugin.Tick: hotkey + HUD badge.
        /// The badge and hotkey are in-game only: the main menu, loading screens and other
        /// non-game scenes hide the badge instead of creating it.</summary>
        internal static void Tick()
        {
            try
            {
                if (!_armed)
                {
                    return;
                }
                if (!InGame())
                {
                    SetHudVisible(false);
                    return;
                }
                if (HotkeyPressed())
                {
                    CycleMode();
                }
                EnsureHud();
                SyncHudScale();
                SetHudVisible(true);
                if (_hudText != null)
                {
                    string label = ModeDisplayName(_mode) + "  [" + _hotkeySpec + "]";
                    if (_hudText.text != label)
                    {
                        _hudText.text = label;
                    }
                }
            }
            catch (Exception e)
            {
                P5_ConsumeLog.WarnOnce("consume.hud", e.ToString());
            }
        }

        private static void EnsureHud()
        {
            if (_hudText != null)
            {
                return;
            }
            UIRoot root = UIRoot.instance;
            if (root == null)
            {
                return;
            }
            var canvasObject = new GameObject("DSPQS_ConsumeHud");
            canvasObject.transform.SetParent(root.transform, false);
            Canvas canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 9990;
            CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
            // The game's UI units: referenceResolution=(uiLayoutHeight, uiLayoutHeight),
            // height-matched (UICanvasScalerHandler.SetCanvas). Synced again in Tick in case the
            // player changes the UI layout height.
            _hudScaler = scaler;
            _hudLayoutHeight = 0;
            SyncHudScale();
            var textObject = new GameObject("ConsumeHudText");
            textObject.transform.SetParent(canvasObject.transform, false);
            RectTransform rect = textObject.AddComponent<RectTransform>();
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            // Tech-tree page tabs occupy the top 0-60 px and the tech-tree research queue starts
            // at 90 px (in game UI units); keep the badge in the 60-90 px gap so it no longer
            // covers the tab buttons. 24 px tall centers the 18 px line inside that gap.
            rect.anchoredPosition = new Vector2(16f, -64f);
            rect.sizeDelta = new Vector2(460f, 24f);
            Text text = textObject.AddComponent<Text>();
            text.font = P6_ItemQualityBadges.ResolveFont(null);
            text.fontSize = 18;
            text.alignment = TextAnchor.MiddleLeft;
            text.color = new Color(1f, 0.82f, 0.29f, 0.9f);
            text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            P6_ItemQualityBadges.EnsureOutline(textObject);
            text.text = ModeDisplayName(_mode) + "  [" + _hotkeySpec + "]";
            _hudRoot = canvasObject;
            _hudText = text;
        }

        /// <summary>v0.22.0: release the HUD badge on plugin teardown.</summary>
        internal static void Shutdown()
        {
            try
            {
                if (_hudRoot != null)
                {
                    UnityEngine.Object.Destroy(_hudRoot);
                }
            }
            catch (Exception)
            {
            }
            _hudRoot = null;
            _hudText = null;
            _hudScaler = null;
            _hudLayoutHeight = 0;
        }

        private static bool InConsumeWindow
        {
            get
            {
                return QualityMath.ConsumeWindowActive(_inPaste > 0, _inHandBuild > 0,
                    _instantFrame != int.MinValue && _instantFrame == SafeFrame());
            }
        }

        /// <summary>
        /// v0.17.0: arm the instant-build window for the current frame. Called from the
        /// `PlayerAction_Inspect.GameTick` prefix when the player is about to instant-build the
        /// hovered ghost prebuild (asm_full.cs:133137-133169). The window never outlives its frame.
        /// </summary>
        internal static void OpenInstantWindow()
        {
            try
            {
                _instantFrame = SafeFrame();
                _instantWindows++;
            }
            catch (Exception)
            {
            }
        }

        internal static bool InstantWindowOpen
        {
            get { return _instantFrame != int.MinValue && _instantFrame == SafeFrame(); }
        }

        internal static long InstantWindows
        {
            get { return _instantWindows; }
        }

        internal static void Apply(Harmony harmony)
        {
            if (harmony == null)
            {
                return;
            }
            try
            {
                if (QualityConfig.Enabled == null || !QualityConfig.Enabled.Value)
                {
                    Disable("quality system disabled");
                    return;
                }
                InitializeMode();
                InitializeHotkey();
                MethodInfo hand = typeof(Player).GetMethod("UseHandItems",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
                    new[] { typeof(int), typeof(int).MakeByRefType() }, null);
                MethodInfo take = typeof(StorageComponent).GetMethod("TakeTailItems",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
                    new[]
                    {
                        typeof(int).MakeByRefType(), typeof(int).MakeByRefType(),
                        typeof(int).MakeByRefType(), typeof(bool)
                    }, null);
                MethodInfo handPrefix = typeof(P4_ConsumePriority).GetMethod("HandPrefix",
                    BindingFlags.NonPublic | BindingFlags.Static);
                MethodInfo handPostfix = typeof(P4_ConsumePriority).GetMethod("HandPostfix",
                    BindingFlags.NonPublic | BindingFlags.Static);
                MethodInfo takePrefix = typeof(P4_ConsumePriority).GetMethod("TakeBestGridPrefix",
                    BindingFlags.NonPublic | BindingFlags.Static);
                MethodInfo click = typeof(BuildTool_Click).GetMethod("CreatePrebuilds",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
                    Type.EmptyTypes, null);
                MethodInfo paste = typeof(BuildTool_BlueprintPaste).GetMethod("CreatePrebuilds",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
                    Type.EmptyTypes, null);
                MethodInfo clickPre = typeof(P4_ConsumePriority).GetMethod("HandBuildPrefix",
                    BindingFlags.NonPublic | BindingFlags.Static);
                MethodInfo clickPost = typeof(P4_ConsumePriority).GetMethod("HandBuildPostfix",
                    BindingFlags.NonPublic | BindingFlags.Static);
                MethodInfo pastePre = typeof(P4_ConsumePriority).GetMethod("PastePrefix",
                    BindingFlags.NonPublic | BindingFlags.Static);
                MethodInfo pastePost = typeof(P4_ConsumePriority).GetMethod("PastePostfix",
                    BindingFlags.NonPublic | BindingFlags.Static);
                if (hand == null || take == null || handPrefix == null || handPostfix == null
                    || takePrefix == null || click == null || paste == null
                    || clickPre == null || clickPost == null || pastePre == null || pastePost == null)
                {
                    Disable("consumption patch targets not found");
                    return;
                }
                harmony.Patch(hand, prefix: new HarmonyMethod(handPrefix)
                {
                    priority = Priority.High
                }, postfix: new HarmonyMethod(handPostfix));
                harmony.Patch(take, prefix: new HarmonyMethod(takePrefix)
                {
                    priority = Priority.High
                });
                MethodInfo clickFinally = typeof(P4_ConsumePriority).GetMethod("HandBuildFinalizer",
                    BindingFlags.NonPublic | BindingFlags.Static);
                MethodInfo pasteFinally = typeof(P4_ConsumePriority).GetMethod("PasteFinalizer",
                    BindingFlags.NonPublic | BindingFlags.Static);
                harmony.Patch(click, prefix: new HarmonyMethod(clickPre),
                    postfix: new HarmonyMethod(clickPost),
                    finalizer: new HarmonyMethod(clickFinally));
                harmony.Patch(paste, prefix: new HarmonyMethod(pastePre),
                    postfix: new HarmonyMethod(pastePost),
                    finalizer: new HarmonyMethod(pasteFinally));
                _armed = true;
                P5_ConsumeLog.Info("[QSystem][consume] patch registered: highest quality building item "
                    + "is consumed first during hand build and blueprint paste (hand swap + best grid)");
                P5_ConsumeLog.Info("[QSystem][consume] armed: prefer high quality building items "
                    + "(preferHighQualityConsume=True)");
            }
            catch (Exception e)
            {
                Disable(e.ToString());
            }
        }

        private static void Disable(string reason)
        {
            _reason = reason;
            _armed = false;
            if (!_warnedInstall)
            {
                _warnedInstall = true;
                P5_ConsumeLog.Warn("[QSystem][consume] install failed: " + reason);
            }
            P5_ConsumeLog.Info("[QSystem][consume] NOT ARMED (vanilla consumption order): " + reason);
        }

        private static void HandBuildPrefix()
        {
            _inHandBuild++;
            _valid = false;
        }

        private static void HandBuildPostfix()
        {
            if (_inHandBuild > 0)
            {
                _inHandBuild--;
            }
            _valid = false;
        }

        private static void PastePrefix()
        {
            _inPaste++;
            _valid = false;
        }

        private static void PastePostfix()
        {
            if (_inPaste > 0)
            {
                _inPaste--;
            }
            _valid = false;
        }

        /// <summary>v0.22.0 (Q-C5): an exception in the vanilla CreatePrebuilds body must not leave
        /// the hand-build window open forever (every later TakeTotals would stay hijacked).</summary>
        private static void HandBuildFinalizer()
        {
            try
            {
                _inHandBuild = 0;
                _valid = false;
            }
            catch (Exception)
            {
            }
        }

        private static void PasteFinalizer()
        {
            try
            {
                _inPaste = 0;
                _valid = false;
            }
            catch (Exception)
            {
            }
        }

        /// <summary>v0.22.0 (Q-C5): close the one-frame instant-build window explicitly.</summary>
        internal static void CloseInstantWindow()
        {
            _instantFrame = int.MinValue;
        }

        internal static string Describe()
        {
            try
            {
                if (!_armed)
                {
                    return "consume priority NOT ARMED (vanilla consumption order, reason: "
                        + (_reason ?? "not applied yet") + ")";
                }
                return "consume priority armed (mode=" + ModeKey(_mode) + ", hotkey=" + _hotkeySpec
                    + "); hand build + blueprint paste + instant build; swapped=" + _swapped
                    + " bestGrid=" + _bestGridPicks + " captured=" + _captured
                    + " instantWindows=" + _instantWindows + ")";
            }
            catch (Exception)
            {
                return "consume priority state unavailable";
            }
        }
    }
}
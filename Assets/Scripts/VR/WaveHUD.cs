using HandsOffMyPlanet.Gameplay;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace HandsOffMyPlanet.VR
{
    /// <summary>
    /// Wave UI (Korean), built at start (no prefab needed):
    ///   - Wave board standing on top of the drawer (moves with it): 웨이브 n/5 with pips, state chip,
    ///     aliens left, village (houses) health, green ground %, and a hint / countdown line.
    ///   - Banner just in front of the drawer for big moments: wave start, wave cleared, victory, game over.
    /// Reads everything from WaveDirector.
    /// </summary>
    public class WaveHUD : MonoBehaviour
    {
        [Tooltip("The board stands on this and the banner shows in front of it (empty = PlayerRig/ToolDrawer).")]
        public Transform drawer;
        [Tooltip("Korean font (Assets/Fonts/NotoSansKR SDF).")]
        public TMP_FontAsset font;
        [Tooltip("Board width as a share of the drawer width.")]
        public float boardWidth = 0.95f;
        [Tooltip("Banner width as a share of the drawer width, and how far in front of the drawer (share of its width).")]
        public float bannerWidth = 1.05f, bannerForward = 0.22f;

        [Header("Colours")]
        public Color panel = new Color(0.05f, 0.07f, 0.13f, 0.97f);
        public Color panelLine = new Color(0.85f, 0.68f, 0.28f, 1f);
        public Color gold = new Color(1f, 0.82f, 0.32f);
        public Color green = new Color(0.47f, 0.86f, 0.36f);
        public Color red = new Color(1f, 0.42f, 0.28f);
        public Color muted = new Color(0.72f, 0.76f, 0.86f);
        public Color barBack = new Color(1f, 1f, 1f, 0.12f);
        public Color skipColor = new Color(0.25f, 0.42f, 0.75f, 1f);

        [Header("Skip button")]
        [Tooltip("A fingertip / controller this close in front of the button (real m) presses it.")]
        public float pressDepth = 0.025f;

        WaveDirector D => WaveDirector.Instance;

        // board (A 수정: UI 에셋 그림으로 조립 — 보라 패널, 웨이브 칸, 아이콘, 칸 게이지)
        RectTransform _board;
        TMP_Text _chip, _aliensVal, _villageVal, _greenVal, _hint;
        Image _chipBg, _flash;
        Image[] _aliensSeg, _villageSeg, _greenSeg;
        Image[] _pips, _pipChecks;
        TMP_Text[] _pipNums;
        // skip button
        Image _skipBg;
        bool _skipTouched;
        float _skipLockUntil, _skipFlashUntil;
        // banner
        Transform _bannerRoot;
        CanvasGroup _bannerGroup;
        TMP_Text _bannerTitle, _bannerSub;
        float _bannerUntil, _flashUntil;

        static Sprite s_round;

        void Start()
        {
            if (!drawer)
            {
                var d = GameObject.Find("PlayerRig/ToolDrawer") ?? GameObject.Find("ToolDrawer");
                if (d) drawer = d.transform;
            }
            s_font = font;
            BuildBoard();
            BuildBanner();
            if (D)
            {
                D.PhaseChanged += OnPhase;
                D.HouseHit += () => _flashUntil = Time.time + 0.25f;
            }
        }

        void OnDestroy()
        {
            if (D) D.PhaseChanged -= OnPhase;
        }

        // ---------------- building ----------------

        static Sprite Round
        {
            get
            {
                if (s_round) return s_round;
                const int size = 64, r = 24;
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "HUDRound" };
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        float dx = Mathf.Max(0f, Mathf.Max(r - x - 0.5f, x + 0.5f - (size - r))), dy = Mathf.Max(0f, Mathf.Max(r - y - 0.5f, y + 0.5f - (size - r)));
                        float a = Mathf.Clamp01(r - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
                        tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                    }
                tex.Apply();
                s_round = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(r, r, r, r));
                return s_round;
            }
        }

        static RectTransform Rect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 offMin, Vector2 offMax)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = anchorMin; rt.anchorMax = anchorMax;
            rt.offsetMin = offMin; rt.offsetMax = offMax;
            return rt;
        }

        static Image Box(string name, Transform parent, Color c, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, float pixelsPerUnit = 1f)
        {
            var img = Rect(name, parent, aMin, aMax, oMin, oMax).gameObject.AddComponent<Image>();
            img.sprite = Round;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = pixelsPerUnit;
            img.color = c;
            img.raycastTarget = false;
            return img;
        }

        static TMP_FontAsset s_font;

        static TMP_Text Text(string name, Transform parent, string s, float size, Color c, TextAlignmentOptions align,
                             Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, bool bold = false)
        {
            var t = Rect(name, parent, aMin, aMax, oMin, oMax).gameObject.AddComponent<TextMeshProUGUI>();
            if (s_font) t.font = s_font;
            t.text = s; t.fontSize = size; t.color = c; t.alignment = align;
            t.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Overflow;
            t.raycastTarget = false;
            return t;
        }

        static Canvas WorldCanvas(string name, Transform parent, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            go.layer = parent ? parent.gameObject.layer : 0;
            go.transform.SetParent(parent, false);
            var c = go.GetComponent<Canvas>();
            c.renderMode = RenderMode.WorldSpace;
            c.sortingOrder = 10;
            ((RectTransform)go.transform).sizeDelta = size;
            go.GetComponent<CanvasScaler>().dynamicPixelsPerUnit = 4f;
            return c;
        }

        // ---------------- UI asset pictures (Resources/HUD) ----------------

        static Sprite S(string n) => Resources.Load<Sprite>("HUD/" + n);

        static Image Pic(string name, Transform parent, string sprite, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, bool sliced = false, float ppu = 1f)
        {
            var img = Rect(name, parent, aMin, aMax, oMin, oMax).gameObject.AddComponent<Image>();
            img.sprite = S(sprite);
            img.type = sliced ? Image.Type.Sliced : Image.Type.Simple;
            img.preserveAspect = !sliced;
            img.pixelsPerUnitMultiplier = ppu;
            img.raycastTarget = false;
            return img;
        }

        static readonly Vector2 TL = new Vector2(0, 1), TR = new Vector2(1, 1);
        const int Segs = 10;

        void BuildBoard()
        {
            const float W = 1000f, H = 500f;
            var c = WorldCanvas("WaveBoard", drawer ? drawer : transform, new Vector2(W, H));
            _board = (RectTransform)c.transform;

            if (drawer)
            {
                // stand on top of the drawer, centred, leaning back a little toward the player (drawer -Z faces the player)
                var b = LocalBounds(drawer);
                float scale = b.size.x * boardWidth / W;
                _board.localScale = Vector3.one * scale;
                _board.localRotation = Quaternion.Euler(-12f, 0f, 0f);
                _board.localPosition = new Vector3(b.center.x, b.max.y + H * 0.5f * scale + b.size.y * 0.04f, b.center.z);
            }

            var root = _board;
            Pic("Panel", root, "Banner_Purple", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, true, 0.7f);
            _flash = Pic("HitFlash", root, "Banner_Purple", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, true, 0.7f);
            _flash.color = new Color(1f, 0.25f, 0.2f, 0f);

            // top row: one tile per wave (done ✓ / now / to come), skip ▶▶, state button
            int total = D ? D.TotalWaves : 5;
            _pips = new Image[total]; _pipNums = new TMP_Text[total]; _pipChecks = new Image[total];
            float tile = Mathf.Min(100f, 560f / total - 20f);
            for (int i = 0; i < total; i++)
            {
                float x = 62f + i * (tile + 20f);
                _pips[i] = Pic("Wave" + (i + 1), root, "Wave_Pending", TL, TL, new Vector2(x, -46f - tile), new Vector2(x + tile, -46f));
                _pipNums[i] = Text("Num", _pips[i].transform, (i + 1).ToString(), 56, Color.white, TextAlignmentOptions.Center, Vector2.zero, Vector2.one, new Vector2(0, 8), Vector2.zero);
                _pipChecks[i] = Pic("Check", _pips[i].transform, "Icon_Check", new Vector2(0.55f, -0.12f), new Vector2(1.08f, 0.42f), Vector2.zero, Vector2.zero);
            }

            _skipBg = Pic("SkipButton", root, "Icon_FastForward", TR, TR, new Vector2(-350, -136), new Vector2(-240, -50));
            _chipBg = Pic("StateButton", root, "Button_Orange", TR, TR, new Vector2(-222, -142), new Vector2(-52, -44), true, 1.8f);
            _chip = Text("StateText", _chipBg.transform, "준비", 36, Color.white, TextAlignmentOptions.Center, Vector2.zero, Vector2.one, new Vector2(10, 4), new Vector2(-10, 0), true);
            _chip.enableAutoSizing = true; _chip.fontSizeMin = 20; _chip.fontSizeMax = 36;

            // rows: icon, name, ten tiles, number on the right
            Stat(root, "Icon_Alien", "외계인", -184f, out _aliensVal, out _aliensSeg);
            Stat(root, "Icon_Village", "마을", -252f, out _villageVal, out _villageSeg);
            Stat(root, "Icon_GreenTerrain", "지구", -320f, out _greenVal, out _greenSeg);

            // hint well inside the purple, clear of the bottom frame (also seen at an angle in the headset)
            _hint = Text("Hint", root, "", 26, muted, TextAlignmentOptions.Center, new Vector2(0, 0), new Vector2(1, 0), new Vector2(90, 96), new Vector2(-90, 128));
            _hint.enableAutoSizing = true; _hint.fontSizeMin = 16; _hint.fontSizeMax = 26;
        }

        void Stat(Transform root, string icon, string label, float y, out TMP_Text value, out Image[] segs)
        {
            Pic(icon + "Pic", root, icon, TL, TL, new Vector2(64, y - 38), new Vector2(144, y + 38));
            Text(icon + "Label", root, label, 36, Color.white, TextAlignmentOptions.MidlineLeft, TL, TL, new Vector2(156, y - 24), new Vector2(290, y + 24), true);
            segs = new Image[Segs];
            const float x0 = 296f, x1 = 730f, gap = 9f;
            float sw = (x1 - x0 - (Segs - 1) * gap) / Segs;
            for (int i = 0; i < Segs; i++)
            {
                float l = x0 + i * (sw + gap);
                segs[i] = Pic(icon + "Seg" + i, root, "Meter_Inactive", TL, TL, new Vector2(l, y - 13), new Vector2(l + sw, y + 13), true, 5f);
            }
            value = Text(icon + "Value", root, "", 38, Color.white, TextAlignmentOptions.MidlineRight, TR, TR, new Vector2(-250, y - 26), new Vector2(-62, y + 26), true);
        }

        static void SetSegs(Image[] segs, float v, string on)
        {
            v = Mathf.Clamp01(v);
            int n = v <= 0.001f ? 0 : Mathf.Clamp(Mathf.CeilToInt(v * segs.Length - 0.001f), 1, segs.Length);
            var onS = S(on); var offS = S("Meter_Inactive");
            for (int i = 0; i < segs.Length; i++)
            {
                var want = i < n ? onS : offS;
                if (segs[i].sprite != want) segs[i].sprite = want;
            }
        }

        void BuildBanner()
        {
            const float W = 1600f, H = 420f;
            var c = WorldCanvas("WaveBanner", drawer ? drawer : transform, new Vector2(W, H));
            _bannerRoot = c.transform;
            if (drawer)
            {
                // just in front of the drawer (its -Z side faces the player), over its middle, sorted above the board
                var b = LocalBounds(drawer);
                float scale = b.size.x * bannerWidth / W;
                _bannerRoot.localScale = Vector3.one * scale;
                _bannerRoot.localRotation = Quaternion.identity;
                _bannerRoot.localPosition = new Vector3(b.center.x, b.center.y, b.min.z - b.size.x * bannerForward);
                c.sortingOrder = 20;
            }
            _bannerGroup = c.gameObject.AddComponent<CanvasGroup>();
            _bannerGroup.alpha = 0f;

            var root = (RectTransform)_bannerRoot;
            // purple panel in the middle, orange marks on both sides (the right ones mirrored)
            Pic("Panel", root, "Banner_Purple", new Vector2(0.11f, 0f), new Vector2(0.89f, 1f), Vector2.zero, Vector2.zero, true, 0.55f);
            Pic("MarkL", root, "Accent_Alert", new Vector2(0f, 0.2f), new Vector2(0.1f, 0.8f), Vector2.zero, Vector2.zero);
            Pic("MarkR", root, "Accent_Alert", new Vector2(0.9f, 0.2f), new Vector2(1f, 0.8f), Vector2.zero, Vector2.zero).rectTransform.localScale = new Vector3(-1f, 1f, 1f);
            // texts kept inside the purple, clear of the bevelled frame (long lines shrink to fit)
            _bannerTitle = Text("Title", root, "", 140, gold, TextAlignmentOptions.Center, new Vector2(0.17f, 0.44f), new Vector2(0.83f, 0.86f), Vector2.zero, Vector2.zero, true);
            _bannerTitle.enableAutoSizing = true; _bannerTitle.fontSizeMin = 40; _bannerTitle.fontSizeMax = 140;
            _bannerSub = Text("Sub", root, "", 50, Color.white, TextAlignmentOptions.Center, new Vector2(0.17f, 0.21f), new Vector2(0.83f, 0.42f), Vector2.zero, Vector2.zero, true);
            _bannerSub.enableAutoSizing = true; _bannerSub.fontSizeMin = 20; _bannerSub.fontSizeMax = 50;
        }

        static Bounds LocalBounds(Transform t)
        {
            var b = new Bounds(Vector3.zero, Vector3.zero);
            bool any = false;
            foreach (var r in t.GetComponentsInChildren<Renderer>())
            {
                if (r is ParticleSystemRenderer || r.GetComponentInParent<Canvas>()) continue;
                var wb = r.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = wb.center + Vector3.Scale(wb.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2f - 1));
                    var p = t.InverseTransformPoint(corner);
                    if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
                }
            }
            return b;
        }

        // ---------------- live ----------------

        void OnPhase(WaveDirector.Phase p, int wave)
        {
            switch (p)
            {
                case WaveDirector.Phase.Intro:
                    Banner("마을을 지켜라!", "서랍장에서 포탑을 핀치로 꺼내 설치하세요", gold, 4.5f); break;
                case WaveDirector.Phase.Fight:
                    Banner("웨이브 " + wave, wave >= D.TotalWaves ? "마지막 웨이브 · 보스가 몰려옵니다!" : "외계인이 몰려옵니다!", Color.white, 2.5f); break;
                case WaveDirector.Phase.Rest:
                    if (D.ShowingClear)   // just cleared, still on the old village
                        Banner("웨이브 " + wave + " 클리어!", "지구 " + Mathf.RoundToInt(D.GreenKept * 100f) + "% 지킴 · 다음 마을로 이동합니다", green, D.clearShow);
                    else                  // new village laid out
                        Banner("웨이브 " + wave + " 마을", "새 마을입니다 · 서랍장에서 포탑을 꺼내 설치하세요", gold, 4f);
                    break;
                case WaveDirector.Phase.Victory when EndScreen.Instance:
                case WaveDirector.Phase.Defeat when EndScreen.Instance:
                    break;   // (A 추가) the ending panel shows it
                case WaveDirector.Phase.Victory:
                    Banner("승리!", "게임 종료 · 행성이 다시 초록으로 물들었습니다", green, 9999f); break;
                case WaveDirector.Phase.Defeat:
                    Banner("게임 종료", "마을이 무너졌습니다 · 웨이브 " + wave + " / " + D.TotalWaves, red, 9999f); break;
            }
        }

        /// <summary>Skip button: label per phase, pressed by a fingertip / controller touching its face.</summary>
        void UpdateSkip(WaveDirector.Phase p)
        {
            bool show = p == WaveDirector.Phase.Intro || p == WaveDirector.Phase.Fight || p == WaveDirector.Phase.Rest;
            _skipBg.gameObject.SetActive(show);
            if (!show) { _skipTouched = false; return; }

            bool touching = Time.time >= _skipLockUntil && Touching((RectTransform)_skipBg.transform);
            if (touching && !_skipTouched)
            {
                _skipLockUntil = Time.time + 1f;   // one press at a time
                _skipFlashUntil = Time.time + 0.2f;
                D.SkipWave();
            }
            _skipTouched = touching;
            _skipBg.color = Time.time < _skipFlashUntil ? new Color(1f, 0.8f, 0.4f) : Color.white;   // (A 수정) ▶▶ icon lights up when pressed
        }

        /// <summary>A fingertip (tracked hand) or a controller touching the face of this rect.</summary>
        bool Touching(RectTransform rt)
        {
            var input = HandRigInput.Current;
            if (!input) return false;
            float realToWorld = Mathf.Max(0.01f, input.Rig.lossyScale.x);
            var r = rt.rect;
            for (int i = 0; i < 2; i++)
            {
                var side = (HandSide)i;
                Vector3 tip;
                if (input.IsHandTracked(side)) { if (!input.TryGetJoint(side, HandJoint.IndexTip, out tip)) continue; }
                else if (!input.TryGetController(side, out tip)) continue;
                var world = input.TrackingSpace.TransformPoint(tip);
                var local = rt.InverseTransformPoint(world);
                if (!r.Contains(new Vector2(local.x, local.y))) continue;
                // distance from the face in world m: in front (-Z, toward the player) up to pressDepth, a little behind too
                float d = local.z * rt.lossyScale.z;
                if (d > -pressDepth * realToWorld && d < pressDepth * 0.6f * realToWorld) return true;
            }
            return false;
        }

        void Banner(string title, string sub, Color c, float seconds)
        {
            _bannerTitle.text = title;
            _bannerTitle.color = c;
            _bannerSub.text = sub;
            _bannerUntil = Time.time + seconds;
            PlaceBanner();
        }

        /// <summary>In front of everything on the drawer (the count labels too, which only get their text after start).</summary>
        void PlaceBanner()
        {
            if (!drawer || !_bannerRoot) return;
            _bannerRoot.gameObject.SetActive(false);   // not part of the bounds
            var b = LocalBounds(drawer);
            var p = _bannerRoot.localPosition;
            _bannerRoot.localPosition = new Vector3(p.x, p.y, b.min.z - b.size.x * bannerForward * 0.5f);
            _bannerRoot.gameObject.SetActive(true);
        }

        void Update()
        {
            // banner fade
            if (_bannerGroup)
            {
                float target = Time.time < _bannerUntil ? 1f : 0f;
                _bannerGroup.alpha = Mathf.MoveTowards(_bannerGroup.alpha, target, Time.deltaTime * (target > 0f ? 4f : 1.6f));
                _bannerRoot.gameObject.SetActive(_bannerGroup.alpha > 0.001f || target > 0f);
            }
            if (!D || !_board) return;

            var p = D.CurrentPhase;
            UpdateSkip(p);   // touch test: every frame

            // the board's texts and bars only change when the numbers behind them change:
            // rebuilt then, not every frame (no new strings, no text re-layout)
            int wave = Mathf.Max(1, D.Wave), total = D.TotalWaves;
            bool clear = D.ShowingClear;
            if (wave != _sWave || total != _sTotal || p != _sPhase || clear != _sClear)
            {
                _sWave = wave; _sTotal = total; _sPhase = p; _sClear = clear;
                _sSecs = -1;   // hint text depends on these too
                switch (p)
                {
                    case WaveDirector.Phase.Intro: Chip("준비"); break;
                    case WaveDirector.Phase.Fight: Chip("전투 중"); break;
                    case WaveDirector.Phase.Rest: Chip(clear ? "클리어" : "준비"); break;
                    case WaveDirector.Phase.Victory: Chip("승리"); break;
                    case WaveDirector.Phase.Defeat: Chip("게임 종료"); break;
                }
                for (int i = 0; i < _pips.Length; i++)
                {
                    bool done = i + 1 < wave || p == WaveDirector.Phase.Victory || (i + 1 == wave && clear);
                    bool now = i + 1 == wave && !done;
                    _pips[i].sprite = S(done ? "Wave_Completed" : now ? "Wave_Active" : "Wave_Pending");
                    _pipChecks[i].enabled = done;
                    _pipNums[i].color = done ? new Color(0.36f, 0.4f, 0.62f) : now ? Color.white : new Color(0.78f, 0.74f, 0.92f);
                }
            }

            // aliens
            bool fighting = p == WaveDirector.Phase.Fight;
            int left = fighting ? D.EnemiesLeft : -1, all = Mathf.Max(1, D.EnemiesTotal);
            if (left != _sLeft || all != _sAll)
            {
                _sLeft = left; _sAll = all;
                _aliensVal.text = fighting ? left + " / " + all : "-";
                SetSegs(_aliensSeg, fighting ? (float)left / all : 0f, "Meter_Red");
            }

            // village
            int alive = D.HousesAlive, houses = D.HousesTotal;
            float hp = D.VillageHealth;
            if (alive != _sAlive || houses != _sHouses) { _sAlive = alive; _sHouses = houses; }
            if (!Mathf.Approximately(hp, _sHp))
            {
                _sHp = hp;
                _villageVal.text = Mathf.RoundToInt(hp * 100f) + "%";
                SetSegs(_villageSeg, hp, hp < 0.3f ? "Meter_Red" : "Meter_Amber");
            }

            // green: how much of this village's green is still there
            float kept = p == WaveDirector.Phase.Victory ? 1f : D.GreenKept;
            int keptPct = Mathf.RoundToInt(kept * 1000f);   // bar moves in 0.1% steps
            if (keptPct != _sKept)
            {
                _sKept = keptPct;
                _greenVal.text = Mathf.RoundToInt(kept * 100f) + "%";
                SetSegs(_greenSeg, kept, "Meter_Green");
            }

            // hint (counts down once a second)
            int secs = Mathf.CeilToInt(D.Countdown);
            if (secs != _sSecs)
            {
                _sSecs = secs;
                switch (p)
                {
                    case WaveDirector.Phase.Intro: _hint.text = "웨이브 1까지 <color=#FFD15A>" + secs + "초</color>  ·  지금 포탑을 설치하세요"; break;
                    case WaveDirector.Phase.Rest:
                        _hint.text = clear ? "곧 새 마을로 바뀝니다"
                            : "웨이브 " + wave + "까지 <color=#FFD15A>" + secs + "초</color>  ·  새 마을에 포탑을 설치하세요"; break;
                    case WaveDirector.Phase.Fight: _hint.text = "지구를 지키세요"; break;   // (asked to keep only this line)
                    case WaveDirector.Phase.Victory: _hint.text = "게임 종료 · 웨이브 " + total + "개를 모두 막았습니다"; break;
                    case WaveDirector.Phase.Defeat: _hint.text = "게임 종료 · 웨이브 " + wave + " / " + total + "에서 마을이 무너졌습니다"; break;
                }
            }

            // house hit flash (only while it shows or fades)
            var fc = _flash.color;
            float flashTo = Time.time < _flashUntil ? 0.28f : 0f;
            if (fc.a != flashTo)
            {
                fc.a = Mathf.MoveTowards(fc.a, flashTo, Time.deltaTime * 2.5f);
                _flash.color = fc;
            }
        }

        // what the board shows now (rebuilt only when these change)
        int _sWave = -1, _sTotal = -1, _sLeft = -2, _sAll = -1, _sAlive = -1, _sHouses = -1, _sKept = -1, _sSecs = -1;
        float _sHp = -1f;
        bool _sClear;
        WaveDirector.Phase _sPhase = (WaveDirector.Phase)(-1);

        void Chip(string s)
        {
            if (_chip.text != s) _chip.text = s;
        }
    }
}

using System.Collections;
using System.Collections.Generic;
using HandsOffMyPlanet.Dig;
using HandsOffMyPlanet.Gameplay;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;

namespace HandsOffMyPlanet.VR
{
    /// <summary>
    /// 시작 화면 (AI 작성). 씬에 하나.
    ///   인트로 : 맵과 서랍장을 숨기고 (우주 배경은 그대로), 눈앞에 큰 화면으로 인트로 그림 + "탭하여 시작".
    ///   톡     : 손가락으로 화면을 누르면 인트로 → 메인 메뉴 모핑. 그림을 부분(로고, UFO 셋, 보스, 행성)으로 잘라 둔 것이
    ///            각자 메인 메뉴 자리로 옮겨 가며 바뀐다. 배경은 부분을 뺀 우주 그림끼리 겹쳐 바뀐다.
    ///   메뉴   : "게임 시작" 버튼을 누르면 화면이 사라지고 맵이 보이며, 그때부터 웨이브 1 준비가 시작된다 (WaveDirector.HoldStart).
    /// 그림은 Resources/Title (인트로·메뉴 그림에서 잘라 낸 PNG), 재질은 Resources/Title/M_TitleLayer.
    /// 누르기는 손 추적 검지 끝으로 판정한다 (화면 앞 touchDepth 안으로 들어오면 한 번). 에디터에서는 Space 키로도 누른다.
    /// </summary>
    [DefaultExecutionOrder(1000)]   // 다른 스크립트들의 Start(HUD 만들기 등)가 끝난 뒤 숨긴다
    public class TitleScreen : MonoBehaviour
    {
        public TMP_FontAsset font;

        [Header("화면 (실제 크기 m)")]
        public float screenWidth = 1f;
        public float distance = 0.4f;   // 팔이 닿는 거리 (손가락으로 눌러야 한다)
        [Tooltip("눈높이보다 이만큼 낮게")]
        public float lowerBy = 0.15f;

        [Header("전환 (초)")]
        public float morphTime = 1.8f;
        public float fadeOutTime = 0.6f;

        [Header("누르기 (실제 크기 m)")]
        [Tooltip("손끝이 화면에서 이 거리 안으로 들어오면 누른 것")]
        public float touchDepth = 0.02f;
        [Tooltip("다시 누르려면 이만큼 떨어졌다가 와야 한다")]
        public float rearmDistance = 0.06f;

        [Header("버튼 (그림 픽셀 기준: 가운데 x, y, 폭, 높이)")]
        public Vector4 startButton = new Vector4(330f, 560f, 420f, 154f);   // Button_Orange 그림 비율 (378:139)
        public Vector4 quitButton = new Vector4(330f, 740f, 420f, 154f);    // 게임 시작 바로 아래, 같은 버튼 그림

        const float ImgW = 1672f, ImgH = 941f;

        // 부분 이름, 인트로 자리, 메뉴 자리 (그림 픽셀: x0, y0, x1, y1)
        static readonly (string name, Vector4 a, Vector4 b, float delay)[] Parts =
        {
            ("planet", new Vector4(378, 640, 1292, 928), new Vector4(612, 440, 1602, 882), 0.00f),
            ("boss",   new Vector4(1252, 215, 1605, 778), new Vector4(1232, 278, 1562, 598), 0.05f),
            ("logo",   new Vector4(95, 15, 1275, 682), new Vector4(100, 28, 572, 282), 0.10f),
            ("ufo_n",  new Vector4(540, 8, 732, 138), new Vector4(828, 128, 1006, 252), 0.15f),
            ("ufo_b",  new Vector4(778, 8, 982, 172), new Vector4(1053, 58, 1237, 188), 0.20f),
            ("ufo_c",  new Vector4(1022, 8, 1242, 172), new Vector4(1278, 108, 1482, 282), 0.25f),
        };

        class Layer
        {
            public Transform t;
            public Material mat;
        }

        Transform _root;
        float _w, _h, _scale;
        Layer _introBg, _menuBg, _button, _quit;
        readonly List<(Layer a, Layer b, Vector4 ra, Vector4 rb, float delay)> _parts = new List<(Layer, Layer, Vector4, Vector4, float)>();
        TextMeshPro _tapText, _buttonText, _quitText;
        readonly List<Renderer> _hiddenRenderers = new List<Renderer>();
        readonly List<Canvas> _hiddenCanvases = new List<Canvas>();
        readonly List<Behaviour> _paused = new List<Behaviour>();   // 타이틀 동안 끈 게임 조작 (맵 돌리기, 땅 파기)
        GameObject _drawer;
        Camera _cam;
        CameraClearFlags _clear;
        Color _bgColor;
        readonly bool[] _armed = { true, true };
        enum Phase { Wait, Intro, Morph, Menu, Leaving }
        Phase _phase = Phase.Wait;

        void Awake()
        {
            WaveDirector.HoldStart = true;   // 게임 시작을 누를 때까지 웨이브를 시작하지 않는다
        }

        IEnumerator Start()
        {
            HideWorld();
            // 헤드셋 추적이 잡혀서 시작 시점(StartViewAnchor)이 맞춰질 때까지 잠깐 기다린다 (에디터는 1초 뒤)
            float t0 = Time.time;
            while (!HeadTracked() && Time.time - t0 < 1f) yield return null;
            yield return new WaitForSeconds(0.3f);
            Build();
            _phase = Phase.Intro;
        }

        static bool HeadTracked()
        {
            var d = InputDevices.GetDeviceAtXRNode(XRNode.CenterEye);
            return d.isValid && d.TryGetFeatureValue(UnityEngine.XR.CommonUsages.isTracked, out var tracked) && tracked;
        }

        // ---------------- 주변 숨기기 ----------------

        void HideWorld()
        {
            var input = HandRigInput.Current;
            _cam = input && input.Head ? input.Head.GetComponent<Camera>() : Camera.main;
            if (_cam)
            {
                _clear = _cam.clearFlags;
                _bgColor = _cam.backgroundColor;
            }
            var map = GameObject.Find("Map");
            if (map) Hide(map.transform);
            // 서랍장(HUD 포함)은 통째로 끈다: 보이지도 잡히지도 않게
            _drawer = GameObject.Find("PlayerRig/ToolDrawer") ?? GameObject.Find("ToolDrawer");
            if (_drawer) _drawer.SetActive(false);
            // 맵이 안 보이는 동안 손으로 맵을 돌리거나 땅을 파지 않게 끈다
            foreach (var b in FindObjectsByType<MapGestureController>(FindObjectsSortMode.None)) Pause(b);
            foreach (var b in FindObjectsByType<TerrainDigger>(FindObjectsSortMode.None)) Pause(b);
            var rim = GameObject.Find("MapRimGlow");
            if (rim) Hide(rim.transform);
        }

        void Pause(Behaviour b)
        {
            if (b && b.enabled) { b.enabled = false; _paused.Add(b); }
        }

        void Hide(Transform root)
        {
            foreach (var r in root.GetComponentsInChildren<Renderer>())
                if (r.enabled) { r.enabled = false; _hiddenRenderers.Add(r); }
            foreach (var c in root.GetComponentsInChildren<Canvas>())
                if (c.enabled) { c.enabled = false; _hiddenCanvases.Add(c); }
        }

        void ShowWorld()
        {
            foreach (var r in _hiddenRenderers) if (r) r.enabled = true;
            foreach (var c in _hiddenCanvases) if (c) c.enabled = true;
            _hiddenRenderers.Clear();
            _hiddenCanvases.Clear();
            foreach (var b in _paused) if (b) b.enabled = true;
            _paused.Clear();
            if (_drawer) _drawer.SetActive(true);
            if (_cam) { _cam.clearFlags = _clear; _cam.backgroundColor = _bgColor; }
        }

        // ---------------- 화면 만들기 ----------------

        void Build()
        {
            var input = HandRigInput.Current;
            _scale = input && input.Rig ? Mathf.Max(0.01f, input.Rig.lossyScale.x) : 1f;
            _root = new GameObject("TitleScreenView").transform;
            Desired(out var pos, out var rot);
            _root.SetPositionAndRotation(pos, rot);
            _w = screenWidth * _scale;
            _h = _w * ImgH / ImgW;

            var mat = Resources.Load<Material>("Title/M_TitleLayer");
            _introBg = MakeLayer("intro_bg", mat, 0, 1f);
            _menuBg = MakeLayer("menu_bg", mat, 1, 0f);
            Place(_introBg, new Vector4(0, 0, ImgW, ImgH));
            Place(_menuBg, new Vector4(0, 0, ImgW, ImgH));
            int order = 2;
            foreach (var p in Parts)
            {
                var a = MakeLayer(p.name + "_a", mat, order++, 1f);
                var b = MakeLayer(p.name + "_b", mat, order++, 0f);
                Place(a, p.a);
                Place(b, p.a);
                _parts.Add((a, b, p.a, p.b, p.delay));
            }

            _tapText = MakeText("탭하여 시작", new Vector4(ImgW * 0.5f, 805f, 600f, 64f), order++);   // 화면 맨 아래(941)와 PLANET 글자 아래(약 670) 사이 가운데

            _button = MakeLayer("Button_Orange", mat, order++, 0f);   // UI 에셋의 주황 버튼 그림
            Place(_button, ButtonRect());
            _buttonText = MakeText("게임 시작", ButtonRectCenter(), order++);
            _buttonText.alpha = 0f;
            _quit = MakeLayer("Button_Orange", mat, order++, 0f);
            Place(_quit, BoxRect(quitButton));
            _quitText = MakeText("게임 종료", LabelRect(quitButton), order++);
            _quitText.alpha = 0f;
        }

        Layer MakeLayer(string tex, Material baseMat, int order, float alpha)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(_root, false);
            var r = go.GetComponent<MeshRenderer>();
            var m = new Material(baseMat);
            if (tex != null)
            {
                var t = Resources.Load<Texture2D>("Title/" + tex);
                if (t) t.wrapMode = TextureWrapMode.Clamp;   // 가장자리에 반대쪽 색이 번지지 않게
                m.mainTexture = t;
            }
            m.color = new Color(1f, 1f, 1f, alpha);
            r.sharedMaterial = m;
            r.sortingOrder = order;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            go.transform.localPosition = new Vector3(0f, 0f, -0.001f * order * _scale);   // 뒤 레이어부터 차례로 앞으로
            return new Layer { t = go.transform, mat = m };
        }

        // 그림 픽셀 사각형 → 화면 위 위치와 크기
        void Place(Layer l, Vector4 px)
        {
            float cx = (px.x + px.z) * 0.5f, cy = (px.y + px.w) * 0.5f;
            var p = l.t.localPosition;
            l.t.localPosition = new Vector3((cx / ImgW - 0.5f) * _w, (0.5f - cy / ImgH) * _h, p.z);
            l.t.localScale = new Vector3((px.z - px.x) / ImgW * _w, (px.w - px.y) / ImgH * _h, 1f);
        }

        Vector4 ButtonRect() => BoxRect(startButton);
        // 버튼 (가운데 x, y, 폭, 높이) → 그림 픽셀 사각형
        static Vector4 BoxRect(Vector4 b) => new Vector4(b.x - b.z * 0.5f, b.y - b.w * 0.5f, b.x + b.z * 0.5f, b.y + b.w * 0.5f);
        // 글자 칸은 버튼 안쪽만 (가로 70%, 세로 50%): 글자가 버튼 밖으로 나오지 않게
        Vector4 ButtonRectCenter() => LabelRect(startButton);
        static Vector4 LabelRect(Vector4 b) => new Vector4(b.x, b.y, b.z * 0.7f, b.w * 0.5f);

        // center x, y, width, height (픽셀)
        TextMeshPro MakeText(string text, Vector4 c, int order)
        {
            var go = new GameObject("Text " + text);
            go.transform.SetParent(_root, false);
            var tmp = go.AddComponent<TextMeshPro>();
            if (font) tmp.font = font;
            tmp.text = text;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = Color.white;
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = 0.01f;
            tmp.fontSizeMax = 10000f;
            tmp.rectTransform.sizeDelta = new Vector2(c.z / ImgW * _w, c.w / ImgH * _h);
            go.transform.localPosition = new Vector3((c.x / ImgW - 0.5f) * _w, (0.5f - c.y / ImgH) * _h, -0.001f * order * _scale);
            tmp.sortingOrder = order;
            return tmp;
        }

        // 눈앞 distance, 눈높이보다 lowerBy 아래, 고개 방향(수평)을 보는 자리
        void Desired(out Vector3 pos, out Quaternion rot)
        {
            var input = HandRigInput.Current;
            var head = input && input.Head ? input.Head : (_cam ? _cam.transform : transform);
            var fwd = head.forward; fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            pos = head.position + fwd * distance * _scale + Vector3.down * lowerBy * _scale;
            rot = Quaternion.LookRotation(fwd, Vector3.up);
        }

        // 헤드셋을 벗었다 쓰거나 재정렬해서 화면이 눈앞에서 많이 벗어나면 (25cm, 35도) 부드럽게 다시 눈앞으로 온다
        bool _following;
        void FollowHead()
        {
            if (!_root || _phase == Phase.Leaving) return;
            Desired(out var pos, out var rot);
            float off = Vector3.Distance(_root.position, pos) / _scale, turn = Quaternion.Angle(_root.rotation, rot);
            if (off > 0.25f || turn > 35f) _following = true;
            if (!_following) return;
            float k = 1f - Mathf.Exp(-6f * Time.deltaTime);
            _root.SetPositionAndRotation(Vector3.Lerp(_root.position, pos, k), Quaternion.Slerp(_root.rotation, rot, k));
            if (off < 0.01f && turn < 1f) _following = false;
        }

        // ---------------- 매 프레임 ----------------

        void Update()
        {
            FollowHead();
            if (_phase == Phase.Intro && _tapText)
                _tapText.alpha = 0.55f + 0.45f * Mathf.Sin(Time.time * 3f);   // 깜빡깜빡

            if (_phase == Phase.Intro && Tapped(null)) StartCoroutine(Morph());
            else if (_phase == Phase.Menu)
            {
                bool hover = FingerOver(ButtonRect());
                _button.mat.color = hover ? Color.white : new Color(0.85f, 0.85f, 0.85f, 1f);   // 손가락이 가까우면 밝게
                if (Tapped(ButtonRect())) StartCoroutine(Leave());
                bool hoverQuit = FingerOver(BoxRect(quitButton));
                _quit.mat.color = hoverQuit ? Color.white : new Color(0.85f, 0.85f, 0.85f, 1f);
                if (Tapped(BoxRect(quitButton))) Quit();
            }
        }

        // 손끝이 화면(또는 rect 안)을 눌렀나. 화면에서 rearmDistance 이상 떨어져 있다가 touchDepth 안으로 들어오면 한 번.
        bool Tapped(Vector4? rect)
        {
            if (Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame) return true;   // 에디터 테스트
            var input = HandRigInput.Current;
            if (!input || !_root) return false;
            bool hit = false;
            for (int s = 0; s < 2; s++)
            {
                if (!input.TryGetJoint((HandSide)s, HandJoint.IndexTip, out var tracked)) continue;
                var local = _root.InverseTransformPoint(input.TrackingSpace.TransformPoint(tracked));
                float front = -local.z / _scale;   // 화면 앞(눈 쪽)으로 떨어진 실제 거리
                if (front > rearmDistance) { _armed[s] = true; continue; }
                if (!_armed[s] || front > touchDepth || front < -0.15f) continue;
                if (!Inside(local, rect ?? new Vector4(0, 0, ImgW, ImgH))) continue;
                _armed[s] = false;
                hit = true;
            }
            return hit;
        }

        bool FingerOver(Vector4 rect)
        {
            var input = HandRigInput.Current;
            if (!input || !_root) return false;
            for (int s = 0; s < 2; s++)
            {
                if (!input.TryGetJoint((HandSide)s, HandJoint.IndexTip, out var tracked)) continue;
                var local = _root.InverseTransformPoint(input.TrackingSpace.TransformPoint(tracked));
                if (-local.z / _scale < 0.15f && Inside(local, rect)) return true;
            }
            return false;
        }

        bool Inside(Vector3 local, Vector4 px)
        {
            float u = local.x / _w + 0.5f, v = 0.5f - local.y / _h;   // 0~1, 그림 기준 (v는 아래로)
            float x = u * ImgW, y = v * ImgH;
            return x >= px.x && x <= px.z && y >= px.y && y <= px.w;
        }

        // ---------------- 전환 ----------------

        IEnumerator Morph()
        {
            _phase = Phase.Morph;
            float tapA = _tapText ? _tapText.alpha : 0f;
            for (float t = 0f; t < morphTime; t += Time.deltaTime)
            {
                float k = t / morphTime;
                SetAlpha(_introBg, 1f - Smooth(k, 0.1f, 0.7f));
                SetAlpha(_menuBg, Smooth(k, 0.1f, 0.7f));
                if (_tapText) _tapText.alpha = tapA * (1f - Smooth(k, 0f, 0.2f));
                foreach (var p in _parts)
                {
                    float m = Smooth(k, p.delay, p.delay + 0.75f);   // 자리 이동 (부분마다 조금씩 늦게)
                    var r = Vector4.Lerp(p.ra, p.rb, m);
                    Place(p.a, r);
                    Place(p.b, r);
                    float swap = Smooth(m, 0.3f, 0.7f);              // 가는 도중에 그림이 메뉴 쪽으로 바뀐다
                    SetAlpha(p.a, 1f - swap);
                    SetAlpha(p.b, swap);
                }
                yield return null;
            }
            foreach (var p in _parts) { Place(p.a, p.rb); Place(p.b, p.rb); SetAlpha(p.a, 0f); SetAlpha(p.b, 1f); }
            SetAlpha(_introBg, 0f);
            SetAlpha(_menuBg, 1f);
            if (_tapText) _tapText.gameObject.SetActive(false);

            for (float t = 0f; t < 0.4f; t += Time.deltaTime)   // 버튼 나타나기
            {
                float k = t / 0.4f;
                _button.mat.color = new Color(0.85f, 0.85f, 0.85f, k);
                _buttonText.alpha = k;
                _quit.mat.color = new Color(0.85f, 0.85f, 0.85f, k);
                _quitText.alpha = k;
                yield return null;
            }
            _quitText.alpha = 1f;
            _buttonText.alpha = 1f;
            _phase = Phase.Menu;
        }

        IEnumerator Leave()
        {
            _phase = Phase.Leaving;
            ShowWorld();   // 맵과 서랍장이 화면 뒤에서 다시 보이기 시작한다
            var mats = new List<(Material m, float a)>();
            // 글자(TMP) 렌더러는 빼야 한다: 그 재질은 글꼴 공용 재질이라 지우면 APK에서 이후 모든 글자가 사라진다
            foreach (var r in _root.GetComponentsInChildren<MeshRenderer>())
                if (!r.GetComponent<TMP_Text>()) mats.Add((r.sharedMaterial, r.sharedMaterial.color.a));
            var texts = _root.GetComponentsInChildren<TextMeshPro>();
            for (float t = 0f; t < fadeOutTime; t += Time.deltaTime)
            {
                float k = 1f - t / fadeOutTime;
                foreach (var (m, a) in mats) { var c = m.color; c.a = a * k; m.color = c; }
                foreach (var tx in texts) tx.alpha = k;
                yield return null;
            }
            WaveDirector.HoldStart = false;   // 이제 웨이브 1 준비 시작
            foreach (var (m, _) in mats) Destroy(m);
            Destroy(_root.gameObject);
            Destroy(gameObject);
        }

        // 게임 종료: 앱을 끈다 (에디터에서는 플레이를 멈춘다)
        static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        static void SetAlpha(Layer l, float a)
        {
            var c = l.mat.color;
            c.a = a;
            l.mat.color = c;
        }

        static float Smooth(float x, float from, float to) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, x));
    }
}

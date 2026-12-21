using System.Collections;
using System.Collections.Generic;
using HandsOffMyPlanet.Gameplay;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HandsOffMyPlanet.VR
{
    /// <summary>
    /// (A 추가) 엔딩 패널: 승리·패배 때 타이틀 화면처럼 눈앞(손이 닿는 거리)에 뜨는 결과 화면. 씬에 하나.
    ///   보라 패널(UI 에셋 Banner_Purple) 위에 결과 제목·설명·기록, 아래에 주황 버튼 둘 (처음으로 / 게임 종료).
    ///   버튼은 타이틀 화면처럼 손 추적 검지 끝으로 누른다 (에디터에서는 R = 처음으로).
    /// 그림: Resources/Ending/Banner_Purple, Resources/Title/Button_Orange, 재질 Resources/Title/M_TitleLayer.
    /// </summary>
    public class EndScreen : MonoBehaviour
    {
        public static EndScreen Instance { get; private set; }

        public TMP_FontAsset font;

        [Header("화면 (실제 크기 m)")]
        public float panelWidth = 0.62f;
        public float distance = 0.42f;
        [Tooltip("눈높이보다 이만큼 낮게")]
        public float lowerBy = 0.08f;

        [Header("타이밍 (초)")]
        [Tooltip("승리 뒤 이만큼 있다가 뜸 (초록이 맵 끝까지 퍼지는 걸 보고)")]
        public float victoryDelay = 6.5f;
        [Tooltip("패배 뒤 이만큼 있다가 뜸 (마을이 지워지는 걸 보고)")]
        public float defeatDelay = 3f;
        public float fadeTime = 0.6f;

        [Header("누르기 (실제 크기 m)")]
        public float touchDepth = 0.02f;
        public float rearmDistance = 0.06f;

        [Header("색")]
        public Color victoryColor = new Color(0.55f, 0.95f, 0.45f);
        public Color defeatColor = new Color(1f, 0.45f, 0.4f);
        public Color statColor = new Color(1f, 0.85f, 0.45f);

        // panel picture 403 x 177 px; the layout below is in those pixels (y down), buttons hang under it
        const float ImgW = 403f, ImgH = 177f;
        static readonly Vector4 RestartBtn = new Vector4(105f, 222f, 176f, 65f);   // centre x, y, width, height (Button_Orange 378:139)
        static readonly Vector4 QuitBtn = new Vector4(298f, 222f, 176f, 65f);

        class Layer { public Transform t; public Material mat; }

        Transform _root;
        float _w, _h, _scale;
        Layer _restart, _quit;
        readonly List<Material> _mats = new List<Material>();
        readonly List<TextMeshPro> _texts = new List<TextMeshPro>();
        readonly bool[] _armed = { true, true };
        bool _ready;

        void Awake() { Instance = this; }
        void OnDestroy() { if (Instance == this) Instance = null; }

        void OnEnable() { if (WaveDirector.Instance) WaveDirector.Instance.PhaseChanged += OnPhase; }
        void Start() { if (WaveDirector.Instance) { WaveDirector.Instance.PhaseChanged -= OnPhase; WaveDirector.Instance.PhaseChanged += OnPhase; } }
        void OnDisable() { if (WaveDirector.Instance) WaveDirector.Instance.PhaseChanged -= OnPhase; }

        void OnPhase(WaveDirector.Phase p, int wave)
        {
            if (p == WaveDirector.Phase.Victory || p == WaveDirector.Phase.Defeat)
                StartCoroutine(Show(p == WaveDirector.Phase.Victory, wave));
        }

        IEnumerator Show(bool won, int wave)
        {
            if (_root) yield break;
            yield return new WaitForSeconds(won ? victoryDelay : defeatDelay);
            var d = WaveDirector.Instance;
            Build(won, wave, d ? d.TotalWaves : wave, d ? (won ? 1f : d.GreenKept) : 0f);
            for (float t = 0f; t < fadeTime; t += Time.deltaTime)
            {
                Fade(t / fadeTime);
                yield return null;
            }
            Fade(1f);
            _ready = true;
        }

        // ---------------- building ----------------

        void Build(bool won, int wave, int total, float earth)
        {
            var input = HandRigInput.Current;
            var cam = Camera.main;
            var head = input && input.Head ? input.Head : (cam ? cam.transform : transform);
            _scale = input && input.Rig ? Mathf.Max(0.01f, input.Rig.lossyScale.x) : 1f;
            var fwd = head.forward; fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();

            _root = new GameObject("EndScreenView").transform;
            _root.SetPositionAndRotation(head.position + fwd * distance * _scale + Vector3.down * lowerBy * _scale,
                                         Quaternion.LookRotation(fwd, Vector3.up));
            _w = panelWidth * _scale;
            _h = _w * ImgH / ImgW;

            var mat = Resources.Load<Material>("Title/M_TitleLayer");
            int order = 0;
            Place(MakeLayer("Ending/Banner_Purple", mat, order++), new Vector4(0, 0, ImgW, ImgH));

            MakeText(won ? "승리!" : "게임 종료", new Vector4(ImgW * 0.5f, 52f, 300f, 52f), order++, won ? victoryColor : defeatColor);
            MakeText(won ? "행성이 다시 초록으로 물들었습니다" : "마을이 무너졌습니다", new Vector4(ImgW * 0.5f, 96f, 310f, 24f), order++, Color.white);
            MakeText(won ? "웨이브 " + total + "개를 모두 막았습니다"
                         : "웨이브 " + wave + " / " + total + " · 지구 " + Mathf.RoundToInt(earth * 100f) + "% 지킴",
                     new Vector4(ImgW * 0.5f, 128f, 300f, 20f), order++, statColor);

            _restart = MakeLayer("Title/Button_Orange", mat, order++);
            Place(_restart, Box(RestartBtn));
            MakeText("처음으로", Label(RestartBtn), order++, Color.white);
            _quit = MakeLayer("Title/Button_Orange", mat, order++);
            Place(_quit, Box(QuitBtn));
            MakeText("게임 종료", Label(QuitBtn), order++, Color.white);
            Fade(0f);
        }

        Layer MakeLayer(string tex, Material baseMat, int order)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(_root, false);
            var r = go.GetComponent<MeshRenderer>();
            var m = baseMat ? new Material(baseMat) : new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            var t = Resources.Load<Texture2D>(tex);
            if (t) t.wrapMode = TextureWrapMode.Clamp;
            m.mainTexture = t;
            r.sharedMaterial = m;
            r.sortingOrder = order;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            go.transform.localPosition = new Vector3(0f, 0f, -0.001f * order * _scale);
            _mats.Add(m);
            return new Layer { t = go.transform, mat = m };
        }

        // picture-pixel rect (x0, y0, x1, y1) → place on the panel (y may go past the picture: buttons under it)
        void Place(Layer l, Vector4 px)
        {
            float cx = (px.x + px.z) * 0.5f, cy = (px.y + px.w) * 0.5f;
            var p = l.t.localPosition;
            l.t.localPosition = new Vector3((cx / ImgW - 0.5f) * _w, (0.5f - cy / ImgH) * _h, p.z);
            l.t.localScale = new Vector3((px.z - px.x) / ImgW * _w, (px.w - px.y) / ImgH * _h, 1f);
        }

        static Vector4 Box(Vector4 b) => new Vector4(b.x - b.z * 0.5f, b.y - b.w * 0.5f, b.x + b.z * 0.5f, b.y + b.w * 0.5f);
        static Vector4 Label(Vector4 b) => new Vector4(b.x, b.y, b.z * 0.7f, b.w * 0.5f);

        // centre x, y, width, height (pixels)
        void MakeText(string text, Vector4 c, int order, Color color)
        {
            var go = new GameObject("Text " + text);
            go.transform.SetParent(_root, false);
            var tmp = go.AddComponent<TextMeshPro>();
            if (font) tmp.font = font;
            tmp.text = text;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = color;
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = 0.01f;
            tmp.fontSizeMax = 10000f;
            tmp.rectTransform.sizeDelta = new Vector2(c.z / ImgW * _w, c.w / ImgH * _h);
            go.transform.localPosition = new Vector3((c.x / ImgW - 0.5f) * _w, (0.5f - c.y / ImgH) * _h, -0.001f * order * _scale);
            tmp.sortingOrder = order;
            _texts.Add(tmp);
        }

        void Fade(float k)
        {
            float s = Mathf.Lerp(0.92f, 1f, Mathf.SmoothStep(0f, 1f, k));   // a little pop, like the title screen
            if (_root) _root.localScale = Vector3.one * s;
            foreach (var m in _mats) { var c = m.color; c.a = k; m.color = c; }
            foreach (var t in _texts) t.alpha = k;
        }

        // ---------------- pressing ----------------

        void Update()
        {
            if (!_ready || !_root) return;
            bool overRestart = FingerOver(Box(RestartBtn)), overQuit = FingerOver(Box(QuitBtn));
            _restart.mat.color = overRestart ? Color.white : new Color(0.85f, 0.85f, 0.85f, 1f);
            _quit.mat.color = overQuit ? Color.white : new Color(0.85f, 0.85f, 0.85f, 1f);
            if ((Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame) || Tapped(Box(RestartBtn))) { StartCoroutine(Leave(false)); return; }
            if (Tapped(Box(QuitBtn))) StartCoroutine(Leave(true));
        }

        IEnumerator Leave(bool quit)
        {
            _ready = false;
            for (float t = 0f; t < fadeTime; t += Time.deltaTime) { Fade(1f - t / fadeTime); yield return null; }
            if (quit)
            {
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
                yield break;
            }
            foreach (var m in _mats) Destroy(m);
            Destroy(_root.gameObject);
            if (WaveDirector.Instance) WaveDirector.Instance.Restart();   // the scene again, from the title screen
        }

        // fingertip came from rearmDistance in front to within touchDepth, inside rect: once
        bool Tapped(Vector4 rect)
        {
            var input = HandRigInput.Current;
            if (!input || !_root) return false;
            bool hit = false;
            for (int s = 0; s < 2; s++)
            {
                if (!input.TryGetJoint((HandSide)s, HandJoint.IndexTip, out var tracked)) continue;
                var local = _root.InverseTransformPoint(input.TrackingSpace.TransformPoint(tracked));
                float front = -local.z * _root.localScale.z / _scale;
                if (front > rearmDistance) { _armed[s] = true; continue; }
                if (!_armed[s] || front > touchDepth || front < -0.15f) continue;
                if (!Inside(local, rect)) continue;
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
                if (-local.z * _root.localScale.z / _scale < 0.15f && Inside(local, rect)) return true;
            }
            return false;
        }

        bool Inside(Vector3 local, Vector4 px)
        {
            float x = (local.x / _w + 0.5f) * ImgW, y = (0.5f - local.y / _h) * ImgH;
            return x >= px.x && x <= px.z && y >= px.y && y <= px.w;
        }
    }
}

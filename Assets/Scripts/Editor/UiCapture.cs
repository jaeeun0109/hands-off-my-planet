// AI 작성 (Claude) — 게임 UI 캡처 (에디터 전용, 빌드에 안 들어감).
// 플레이 중 메뉴 HandsOffMyPlanet/UI 캡처 를 누르면, 지금 보이는 UI(타이틀 화면, 웨이브 판, 큰 글씨 배너)를
// 각각 정면에서 찍어 Docs/Portfolio/<날짜>/ 에 PNG로 저장한다.
// 방식: UI 정면에 임시 정사영 카메라를 세우고 렌더 텍스처에 한 장 그린 뒤 PNG로 저장 (Unity MCP screenshot-camera와 같은 원리).
// 카메라는 UI 바로 앞에서 UI 두께만큼만 그려서, 앞뒤에 있는 맵이나 서랍장이 끼어들지 않는다.
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace HandsOffMyPlanet.EditorTools
{
    public static class UiCapture
    {
        const int Width = 1600;
        static readonly Color Background = new Color(0.047f, 0.063f, 0.14f, 1f);   // 우주 배경과 비슷한 남색

        [MenuItem("HandsOffMyPlanet/UI 캡처")]
        static void CaptureAll()
        {
            if (!Application.isPlaying) { Debug.LogWarning("UI 캡처: 플레이 중에 눌러 주세요."); return; }
            string dir = Path.Combine(Application.dataPath, "..", "Docs", "Portfolio", DateTime.Now.ToString("yyyy-MM-dd"));
            Directory.CreateDirectory(dir);
            string stamp = DateTime.Now.ToString("HHmmss");
            int n = 0;

            var title = GameObject.Find("TitleScreenView");
            if (title && TryRendererBounds(title.transform, out var c, out var size))
                n += Save(Capture(c, title.transform.forward, title.transform.up, size, 0.1f), dir, "title_" + stamp);   // 타이틀은 레이어가 앞뒤로 조금 떨어져 있다

            foreach (var canvas in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))   // 꺼진 배너도
            {
                if (canvas.renderMode != RenderMode.WorldSpace) continue;
                if (canvas.name != "WaveBoard" && canvas.name != "WaveBanner") continue;
                // 배너는 몇 초만 떠 있어서, 찍는 동안만 마지막 내용으로 띄운다
                var group = canvas.GetComponent<CanvasGroup>();
                bool wasActive = canvas.gameObject.activeSelf;
                float wasAlpha = group ? group.alpha : 1f;
                canvas.gameObject.SetActive(true);
                if (group) group.alpha = 1f;
                Canvas.ForceUpdateCanvases();
                var rt = (RectTransform)canvas.transform;
                var corners = new Vector3[4];
                rt.GetWorldCorners(corners);   // 왼아래, 왼위, 오른위, 오른아래
                var center = (corners[0] + corners[2]) * 0.5f;
                var sz = new Vector2(Vector3.Distance(corners[0], corners[3]), Vector3.Distance(corners[0], corners[1]));
                // 배너 양옆 장식은 캔버스 밖으로 조금 나간다: 가로를 넉넉히
                if (canvas.name == "WaveBanner") sz.x *= 1.1f;
                n += Save(Capture(center, rt.forward, rt.up, sz), dir, (canvas.name == "WaveBoard" ? "wave_board_" : "wave_banner_") + stamp);
                if (group) group.alpha = wasAlpha;
                canvas.gameObject.SetActive(wasActive);
            }
            Debug.Log(n > 0 ? $"UI 캡처: {n}장 저장 → {Path.GetFullPath(dir)}" : "UI 캡처: 지금 보이는 UI가 없습니다.");
        }

        // 타이틀 화면을 손 없이 한 단계 넘긴다 (인트로 → 모핑, 메인 메뉴 → 게임 시작). 캡처할 때 쓰는 에디터 전용 메뉴.
        [MenuItem("HandsOffMyPlanet/타이틀 다음 단계")]
        static void TitleNext()
        {
            if (!Application.isPlaying) return;
            var ts = UnityEngine.Object.FindFirstObjectByType<HandsOffMyPlanet.VR.TitleScreen>();
            if (!ts) { Debug.Log("타이틀 화면이 없습니다."); return; }
            const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            string phase = ts.GetType().GetField("_phase", F).GetValue(ts).ToString();
            string step = phase == "Intro" ? "Morph" : phase == "Menu" ? "Leave" : null;
            if (step == null) { Debug.Log("타이틀: 지금은 넘길 수 없는 단계 (" + phase + ")"); return; }
            ts.StartCoroutine((System.Collections.IEnumerator)ts.GetType().GetMethod(step, F).Invoke(ts, null));
            Debug.Log("타이틀: " + phase + " → 다음 단계");
        }

        // 렌더러들(글자 포함)을 감싸는 크기를 그 오브젝트 기준(가로·세로)으로 구한다
        static bool TryRendererBounds(Transform root, out Vector3 center, out Vector2 size)
        {
            center = root.position; size = Vector2.zero;
            bool any = false;
            Vector2 min = Vector2.positiveInfinity, max = Vector2.negativeInfinity;
            foreach (var r in root.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled) continue;
                var b = r.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var p = root.InverseTransformPoint(b.center + Vector3.Scale(b.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2f - 1)));
                    min = Vector2.Min(min, p); max = Vector2.Max(max, p); any = true;
                }
            }
            if (!any) return false;
            var localCenter = (min + max) * 0.5f;
            center = root.TransformPoint(new Vector3(localCenter.x, localCenter.y, 0f));
            size = Vector2.Scale(max - min, new Vector2(root.lossyScale.x, root.lossyScale.y));
            return size.x > 0f && size.y > 0f;
        }

        // UI 앞면(-forward 쪽)에서 forward 방향으로 본다. 앞뒤로 UI 두께 정도만 그린다.
        static Texture2D Capture(Vector3 center, Vector3 forward, Vector3 up, Vector2 size, float slabShare = 0.01f)
        {
            size *= 1.04f;   // 가장자리 여유
            int w = Width, h = Mathf.Max(1, Mathf.RoundToInt(Width * size.y / size.x));
            float depth = Mathf.Max(size.x, size.y) * 0.25f;

            var go = new GameObject("UiCaptureCamera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            cam.enabled = false;
            cam.orthographic = true;
            cam.orthographicSize = size.y * 0.5f;
            cam.aspect = (float)w / h;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Background;
            float slab = Mathf.Max(size.x, size.y) * slabShare;   // UI 앞뒤로 아주 얇게만 그린다 (뒤에 있는 서랍장 물건이 안 찍히게)
            cam.nearClipPlane = depth - slab;
            cam.farClipPlane = depth + slab;
            cam.transform.SetPositionAndRotation(center - forward * depth, Quaternion.LookRotation(forward, up));

            var rt = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = 8;
            var prev = RenderTexture.active;
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            cam.targetTexture = null;
            RenderTexture.ReleaseTemporary(rt);
            UnityEngine.Object.DestroyImmediate(go);
            return tex;
        }

        static int Save(Texture2D tex, string dir, string name)
        {
            var path = Path.Combine(dir, name + ".png");
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            return 1;
        }
    }
}

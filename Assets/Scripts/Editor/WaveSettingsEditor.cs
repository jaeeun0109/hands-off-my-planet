using System.Collections.Generic;
using System.Linq;
using HandsOffMyPlanet.Gameplay;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace HandsOffMyPlanet.EditorTools
{
    /// <summary>
    /// WaveSettings 인스펙터를 웨이브 × 항목 표로 보여 줌 (칸을 바로 고침).
    ///   - 적: 일반·보스 수, 나오는 간격, 동시 최대, 체력·속도·공격력 배율
    ///   - 서랍장: 포탑 종류별·울타리 개수
    ///   - 지형: 씬의 VillageLayouts (주황 구역 개수·폭·깊이, 마을 모으기)
    ///   - 아래에 웨이브별 난이도 막대 (적 위협도 vs 포탑 수)
    /// </summary>
    [CustomEditor(typeof(WaveSettings))]
    public class WaveSettingsEditor : Editor
    {
        const float LabelW = 64f, CellW = 62f, RowH = 20f;
        static readonly string[] DefaultItems = { "Turret_1", "Turret_2", "Turret_3", "Turret_4", "Fence" };

        // the threat bar: one boss counts as this many aliens
        static float _bossWeight = 6f;
        static bool _showRaw;
        Vector2 _scroll;

        static GUIStyle _head, _rowLabel, _center;

        void Styles()
        {
            if (_head != null) return;
            _head = new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleCenter, wordWrap = true };
            _rowLabel = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleLeft };
            _center = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter };
        }

        public override void OnInspectorGUI()
        {
            Styles();
            serializedObject.Update();
            var waves = serializedObject.FindProperty("waves");

            EditorGUILayout.LabelField("웨이브별 설정표", EditorStyles.largeLabel);
            EditorGUILayout.HelpBox("칸을 바로 고치면 됩니다. 배율은 프리팹 값에 곱함 (1 = 그대로). 포탑·울타리 = 그 웨이브에 서랍장에서 꺼낼 수 있는 개수.\n" +
                                    "소환 최소/최대m = 외계인이 초록 땅에서 이만큼 떨어진 주황 땅에서 나옴 (가까울수록 어려움, 0 = 기본값).\n" +
                                    "빠져나감 = 잡고 있으면 이 초 뒤 손에서 빠져나감 (0 = 프리팹 값) / 낙하 +버팀 = 세게 떨어져도 이만큼 더 버팀. 손으로 던지기만으로는 못 막게 하는 값.", MessageType.None);

            _scroll = EditorGUILayout.BeginScrollView(_scroll, GUILayout.MinHeight(RowH * (waves.arraySize + 3) + 30f));

            // ---------- enemies ----------
            Section("적", new Color(0.85f, 0.35f, 0.3f));
            Header("일반", "보스", "간격(초)", "동시 최대", "체력 ×", "속도 ×", "공격 ×", "소환 최소m", "소환 최대m", "빠져나감(초)", "낙하 +버팀");
            for (int w = 0; w < waves.arraySize; w++)
            {
                var e = waves.GetArrayElementAtIndex(w);
                using (new EditorGUILayout.HorizontalScope())
                {
                    RowLabel(w);
                    Int(e, "aliens", 0);
                    Int(e, "bosses", 0);
                    Float(e, "interval", 0.1f);
                    Int(e, "maxAlive", 1);
                    Float(e, "healthMultiplier", 0.1f);
                    Float(e, "speedMultiplier", 0.1f);
                    Float(e, "damageMultiplier", 0.1f);
                    Float(e, "spawnGapMin", 0f);
                    Float(e, "spawnGapMax", 0f);
                    Float(e, "escapeAfter", 0f);
                    Int(e, "extraFalls", 0);
                }
            }

            // ---------- drawer items ----------
            var ids = ItemIds(waves);
            GUILayout.Space(8);
            Section("서랍장 (설치할 수 있는 개수)", new Color(0.35f, 0.6f, 0.9f));
            Header(ids.Select(Pretty).Concat(new[] { "포탑 합" }).ToArray());
            for (int w = 0; w < waves.arraySize; w++)
            {
                var items = waves.GetArrayElementAtIndex(w).FindPropertyRelative("items");
                using (new EditorGUILayout.HorizontalScope())
                {
                    RowLabel(w);
                    int turrets = 0;
                    foreach (var id in ids)
                    {
                        var c = ItemCount(items, id);
                        int v = EditorGUILayout.DelayedIntField(c != null ? c.intValue : 0, GUILayout.Width(CellW));
                        if (v < 0) v = 0;
                        if (c == null && v != 0) c = AddItem(items, id);
                        if (c != null) c.intValue = v;
                        if (id.StartsWith("Turret")) turrets += v;
                    }
                    GUILayout.Label(turrets.ToString(), _center, GUILayout.Width(CellW));
                }
            }

            // ---------- terrain (scene) ----------
            GUILayout.Space(8);
            var layouts = Object.FindFirstObjectByType<VillageLayouts>();
            Section("지형 (열린 씬의 GameSystems › VillageLayouts)", new Color(0.4f, 0.75f, 0.35f));
            if (!layouts)
                EditorGUILayout.HelpBox("HANDS OFF MY PLANET 씬을 열면 여기서 웨이브별 주황 구역·마을 크기도 같이 고칠 수 있습니다.", MessageType.Info);
            else
            {
                var so = new SerializedObject(layouts);
                so.Update();
                var aa = so.FindProperty("autoArrange");
                aa.boolValue = EditorGUILayout.ToggleLeft("게임 시작 때 마을 자동 정리 (끄면 프리팹·씬에 놓인 그대로 나옴)", aa.boolValue);
                Header("주황 구역 수", "구역 폭(m)", "구역 깊이(m)", "구역 방향(°)", "마을 모으기");
                var zc = so.FindProperty("zoneCount");
                var zr = so.FindProperty("zoneRadius");
                var zd = so.FindProperty("zoneDepth");
                var za = so.FindProperty("zoneAngle");
                var vs = so.FindProperty("villageScale");
                if (za.arraySize < waves.arraySize) za.arraySize = waves.arraySize;
                for (int w = 0; w < waves.arraySize; w++)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        RowLabel(w);
                        ArrInt(zc, w);
                        ArrFloat(zr, w);
                        ArrFloat(zd, w);
                        ArrAngle(za, w);
                        ArrFloat(vs, w);
                        int n = w < zc.arraySize ? zc.GetArrayElementAtIndex(w).intValue : 0;
                        GUILayout.Label(n == 0 ? "마을 원만 초록 · 사방에서 등장" : $"맵 끝까지 초록 · 주황 {n}곳에서 등장", EditorStyles.miniLabel);
                    }
                }
                EditorGUILayout.Space(4);
                Header("전 웨이브 초록 유지", "추가 구역 방향(°)", "추가 구역 폭(m)", "추가 구역 깊이(m)");
                var kp = so.FindProperty("keepPreviousGreen");
                var ea = so.FindProperty("extraZoneAngle");
                var er = so.FindProperty("extraZoneRadius");
                var ed = so.FindProperty("extraZoneDepth");
                foreach (var arr in new[] { kp, ea, er, ed }) if (arr.arraySize < waves.arraySize) arr.arraySize = waves.arraySize;
                for (int w = 0; w < waves.arraySize; w++)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        RowLabel(w);
                        var b = kp.GetArrayElementAtIndex(w);
                        using (new EditorGUILayout.HorizontalScope(GUILayout.Width(CellW)))
                        {
                            GUILayout.FlexibleSpace();
                            b.boolValue = EditorGUILayout.Toggle(b.boolValue, GUILayout.Width(18));
                            GUILayout.FlexibleSpace();
                        }
                        ArrAngle(ea, w);
                        ArrFloat(er, w);
                        ArrFloat(ed, w);
                        GUILayout.Label(b.boolValue ? $"웨이브 {w} 초록 + 이 웨이브 초록" : "", EditorStyles.miniLabel);
                    }
                }
                if (so.ApplyModifiedProperties()) EditorSceneManager.MarkSceneDirty(layouts.gameObject.scene);
                EditorGUILayout.LabelField("  추가 구역 방향 -1 = 없음 (초록의 한쪽 팔을 떼어 주황으로 만들 때). 전 웨이브 초록 유지 = 초록이 웨이브마다 넓어지기만 함", EditorStyles.miniLabel);
                EditorGUILayout.LabelField("  0 = 그 웨이브는 마을 원 밖이 전부 주황. 구역 방향 -1 = 집 적은 쪽 자동, 0~360 = 고정 (0 = 맵 위쪽 +Z). 마을 모으기 1 = 도안 그대로 (씬 저장 필요)", EditorStyles.miniLabel);
            }

            EditorGUILayout.EndScrollView();

            // ---------- difficulty bars ----------
            GUILayout.Space(10);
            Section("난이도 한눈에", new Color(0.95f, 0.75f, 0.25f));
            _bossWeight = EditorGUILayout.Slider(new GUIContent("보스 1 = 일반 몇 마리", "위협도 계산에만 씀"), _bossWeight, 1f, 20f);
            DrawBars(waves, ids);

            // ---------- add / remove ----------
            GUILayout.Space(6);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("+ 웨이브 추가 (마지막 복사)"))
                {
                    waves.arraySize++;
                }
                using (new EditorGUI.DisabledScope(waves.arraySize <= 1))
                    if (GUILayout.Button("− 마지막 웨이브 삭제")) waves.arraySize--;
            }

            GUILayout.Space(6);
            _showRaw = EditorGUILayout.Foldout(_showRaw, "원래 인스펙터 (목록 그대로)");
            if (_showRaw) DrawPropertiesExcluding(serializedObject, "m_Script");

            serializedObject.ApplyModifiedProperties();
        }

        // ---------------- difficulty chart ----------------

        void DrawBars(SerializedProperty waves, List<string> ids)
        {
            int n = waves.arraySize;
            var threat = new float[n];
            var turrets = new int[n];
            for (int w = 0; w < n; w++)
            {
                var e = waves.GetArrayElementAtIndex(w);
                float a = e.FindPropertyRelative("aliens").intValue + e.FindPropertyRelative("bosses").intValue * _bossWeight;
                threat[w] = a * e.FindPropertyRelative("healthMultiplier").floatValue
                              * e.FindPropertyRelative("damageMultiplier").floatValue
                              * e.FindPropertyRelative("speedMultiplier").floatValue;
                var items = e.FindPropertyRelative("items");
                foreach (var id in ids)
                    if (id.StartsWith("Turret")) { var c = ItemCount(items, id); if (c != null) turrets[w] += c.intValue; }
            }
            float maxT = Mathf.Max(1f, threat.DefaultIfEmpty(1f).Max());
            int maxP = Mathf.Max(1, turrets.DefaultIfEmpty(1).Max());

            var threatCol = new Color(0.9f, 0.35f, 0.3f);
            var turretCol = new Color(0.35f, 0.6f, 0.95f);
            using (new EditorGUILayout.HorizontalScope())
            {
                Legend(threatCol, "적 위협도 = (일반 + 보스×가중) × 체력 × 공격 × 속도");
                Legend(turretCol, "포탑 수");
            }

            for (int w = 0; w < n; w++)
            {
                var r = GUILayoutUtility.GetRect(10f, 34f, GUILayout.ExpandWidth(true));
                var label = new Rect(r.x, r.y, LabelW, r.height);
                GUI.Label(label, $"웨이브 {w + 1}", _rowLabel);
                float x0 = r.x + LabelW, width = Mathf.Max(40f, r.width - LabelW - 70f);

                var bg = new Rect(x0, r.y + 3, width, 12);
                EditorGUI.DrawRect(bg, new Color(0, 0, 0, 0.15f));
                EditorGUI.DrawRect(new Rect(x0, r.y + 3, width * threat[w] / maxT, 12), threatCol);
                GUI.Label(new Rect(x0 + width + 4, r.y, 70, 16), threat[w].ToString("0"), EditorStyles.miniLabel);

                var bg2 = new Rect(x0, r.y + 18, width, 12);
                EditorGUI.DrawRect(bg2, new Color(0, 0, 0, 0.15f));
                EditorGUI.DrawRect(new Rect(x0, r.y + 18, width * turrets[w] / maxP, 12), turretCol);
                GUI.Label(new Rect(x0 + width + 4, r.y + 15, 70, 16), $"포탑 {turrets[w]}", EditorStyles.miniLabel);
            }

            // threat per turret: how much each turret has to hold back
            var line = "포탑 1개당 위협도:  ";
            for (int w = 0; w < n; w++) line += $"W{w + 1} {(turrets[w] > 0 ? (threat[w] / turrets[w]).ToString("0") : "—")}   ";
            EditorGUILayout.LabelField(line, EditorStyles.miniLabel);
        }

        static void Legend(Color c, string text)
        {
            var r = GUILayoutUtility.GetRect(12, 12, GUILayout.Width(12));
            r.y += 3;
            EditorGUI.DrawRect(new Rect(r.x, r.y, 10, 10), c);
            GUILayout.Label(text, EditorStyles.miniLabel);
        }

        // ---------------- table helpers ----------------

        static void Section(string title, Color c)
        {
            var r = GUILayoutUtility.GetRect(10f, 20f, GUILayout.ExpandWidth(true));
            EditorGUI.DrawRect(new Rect(r.x, r.y + 2, 4, r.height - 4), c);
            GUI.Label(new Rect(r.x + 8, r.y, r.width - 8, r.height), title, EditorStyles.boldLabel);
        }

        void Header(params string[] cols)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("", GUILayout.Width(LabelW));
                foreach (var c in cols) GUILayout.Label(c, _head, GUILayout.Width(CellW), GUILayout.Height(28));
            }
        }

        void RowLabel(int w) => GUILayout.Label($"웨이브 {w + 1}", _rowLabel, GUILayout.Width(LabelW), GUILayout.Height(RowH));

        static void Int(SerializedProperty e, string name, int min)
        {
            var p = e.FindPropertyRelative(name);
            p.intValue = Mathf.Max(min, EditorGUILayout.DelayedIntField(p.intValue, GUILayout.Width(CellW)));
        }

        static void Float(SerializedProperty e, string name, float min)
        {
            var p = e.FindPropertyRelative(name);
            p.floatValue = Mathf.Max(min, EditorGUILayout.DelayedFloatField(p.floatValue, GUILayout.Width(CellW)));
        }

        static void ArrInt(SerializedProperty arr, int i)
        {
            if (i >= arr.arraySize) arr.arraySize = i + 1;
            var p = arr.GetArrayElementAtIndex(i);
            p.intValue = Mathf.Max(0, EditorGUILayout.DelayedIntField(p.intValue, GUILayout.Width(CellW)));
        }

        /// <summary>A direction cell: -1 (auto / none) or 0~360°.</summary>
        static void ArrAngle(SerializedProperty arr, int i)
        {
            if (i >= arr.arraySize) arr.arraySize = i + 1;
            var p = arr.GetArrayElementAtIndex(i);
            float v = EditorGUILayout.DelayedFloatField(p.floatValue, GUILayout.Width(CellW));
            p.floatValue = v < 0f ? -1f : Mathf.Repeat(v, 360f);
        }

        static void ArrFloat(SerializedProperty arr, int i)
        {
            if (i >= arr.arraySize) arr.arraySize = i + 1;
            var p = arr.GetArrayElementAtIndex(i);
            p.floatValue = Mathf.Max(0f, EditorGUILayout.DelayedFloatField(p.floatValue, GUILayout.Width(CellW)));
        }

        static List<string> ItemIds(SerializedProperty waves)
        {
            var ids = new List<string>(DefaultItems);
            for (int w = 0; w < waves.arraySize; w++)
            {
                var items = waves.GetArrayElementAtIndex(w).FindPropertyRelative("items");
                for (int i = 0; i < items.arraySize; i++)
                {
                    var id = items.GetArrayElementAtIndex(i).FindPropertyRelative("itemId").stringValue;
                    if (!string.IsNullOrEmpty(id) && !ids.Contains(id)) ids.Add(id);
                }
            }
            return ids;
        }

        static string Pretty(string id) => id.StartsWith("Turret_") ? "포탑 " + id.Substring(7) : id == "Fence" ? "울타리" : id;

        static SerializedProperty ItemCount(SerializedProperty items, string id)
        {
            for (int i = 0; i < items.arraySize; i++)
            {
                var it = items.GetArrayElementAtIndex(i);
                if (it.FindPropertyRelative("itemId").stringValue == id) return it.FindPropertyRelative("count");
            }
            return null;
        }

        static SerializedProperty AddItem(SerializedProperty items, string id)
        {
            items.arraySize++;
            var it = items.GetArrayElementAtIndex(items.arraySize - 1);
            it.FindPropertyRelative("itemId").stringValue = id;
            return it.FindPropertyRelative("count");
        }
    }
}

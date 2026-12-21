using System;
using System.Collections.Generic;

namespace HandsOffMyPlanet.Gameplay
{
    /// <summary>
    /// 서랍장 물건(포탑·울타리)이 이번 웨이브에 몇 개 남았는지. 웨이브가 시작될 때 WaveSettings 값으로 채워지고,
    /// 꺼내면 1 줄고, 설치 못 하고 사라지면(버림·안 되는 곳) 다시 1 돌아옴.
    /// 목록에 없는 물건은 제한 없음.
    /// </summary>
    public static class ItemStock
    {
        static readonly Dictionary<string, int> s_left = new Dictionary<string, int>();

        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetOnPlay() { s_left.Clear(); Changed = null; }

        /// <summary>남은 개수가 바뀜 (itemId). 서랍장 칸의 숫자 표시가 듣는다.</summary>
        public static event Action<string> Changed;

        /// <summary>제한이 걸린 물건인지 (웨이브 설정에 들어 있음).</summary>
        public static bool IsLimited(string itemId) => !string.IsNullOrEmpty(itemId) && s_left.ContainsKey(itemId);

        /// <summary>남은 개수. 제한 없는 물건은 -1.</summary>
        public static int Left(string itemId) => IsLimited(itemId) ? s_left[itemId] : -1;

        public static bool CanTake(string itemId) => !IsLimited(itemId) || s_left[itemId] > 0;

        /// <summary>하나 꺼냄. 남은 게 없으면 false.</summary>
        public static bool Take(string itemId)
        {
            if (!IsLimited(itemId)) return true;
            if (s_left[itemId] <= 0) return false;
            s_left[itemId]--;
            Changed?.Invoke(itemId);
            return true;
        }

        /// <summary>설치 못 하고 사라진 물건을 되돌림.</summary>
        public static void Return(string itemId)
        {
            if (!IsLimited(itemId)) return;
            s_left[itemId]++;
            Changed?.Invoke(itemId);
        }

        /// <summary>웨이브 시작: 그 웨이브 개수로 새로 채움 (이미 설치한 포탑은 맵에 그대로 남음).</summary>
        public static void Fill(WaveSettings.Wave wave)
        {
            var ids = new List<string>(s_left.Keys);
            s_left.Clear();
            if (wave != null)
                foreach (var i in wave.items)
                    if (!string.IsNullOrEmpty(i.itemId)) { s_left[i.itemId] = Math.Max(0, i.count); ids.Add(i.itemId); }
            foreach (var id in ids) Changed?.Invoke(id);
        }

        /// <summary>제한 전부 해제 (테스트·씬 전환).</summary>
        public static void Clear()
        {
            var ids = new List<string>(s_left.Keys);
            s_left.Clear();
            foreach (var id in ids) Changed?.Invoke(id);
        }
    }
}

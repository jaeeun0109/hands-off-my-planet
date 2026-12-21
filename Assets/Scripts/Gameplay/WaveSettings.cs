using System;
using System.Collections.Generic;
using UnityEngine;

namespace HandsOffMyPlanet.Gameplay
{
    /// <summary>
    /// 웨이브 1~5 설정 한 곳에 모음: 나오는 적 수, 적 강화, 서랍장에서 꺼낼 수 있는 포탑·울타리 개수.
    /// Assets/Settings/WaveSettings.asset 을 Inspector에서 고치면 됨. 웨이브는 1부터 셈.
    /// </summary>
    [CreateAssetMenu(menuName = "HandsOffMyPlanet/Wave Settings", fileName = "WaveSettings")]
    public class WaveSettings : ScriptableObject
    {
        [Serializable]
        public class ItemCount
        {
            [Tooltip("서랍장 칸의 itemId (Turret_1 ~ Turret_4, Fence)")]
            public string itemId;
            [Tooltip("이번 웨이브에 꺼내서 설치할 수 있는 개수")]
            public int count;
        }

        [Serializable]
        public class Wave
        {
            [Header("나오는 적")]
            [Tooltip("일반 적 수")]
            public int aliens = 10;
            [Tooltip("보스 수 (일반 적 사이사이에 고르게 섞여 나옴)")]
            public int bosses;
            [Tooltip("나오는 간격 (초). 짧을수록 몰려옴")]
            public float interval = 2.5f;
            [Tooltip("한 번에 맵에 있을 수 있는 최대 수")]
            public int maxAlive = 10;
            [Tooltip("초록 땅에서 최소 이만큼(m) 떨어져 나옴. 0 = EnemySpawner 기본값")]
            public float spawnGapMin;
            [Tooltip("초록 땅에서 최대 이만큼(m) 안에서 나옴. 가까울수록 빨리 닿아 어려움. 0 = EnemySpawner 기본값")]
            public float spawnGapMax;

            [Header("적 강화 (프리팹 값에 곱함, 1 = 그대로)")]
            public float healthMultiplier = 1f;
            public float speedMultiplier = 1f;
            public float damageMultiplier = 1f;

            [Header("손으로 던지기만으로는 못 막게")]
            [Tooltip("잡고 있으면 이 초 뒤에 빠져나감 (0 = 프리팹 값). 보스는 프리팹 값과 이것 중 짧은 쪽")]
            public float escapeAfter;
            [Tooltip("땅에 세게 떨어져도 이만큼 더 버팀 (프리팹 값에 더함: 일반 1, 보스 3). 맵 밖으로 던지면 그대로 바로 사라짐")]
            public int extraFalls;

            [Header("서랍장에서 꺼낼 수 있는 개수")]
            public List<ItemCount> items = new List<ItemCount>();

            public int CountOf(string itemId)
            {
                foreach (var i in items) if (i.itemId == itemId) return i.count;
                return 0;
            }
        }

        [Tooltip("웨이브 1부터 차례로")]
        public List<Wave> waves = new List<Wave>();

        public int Count => waves.Count;

        /// <summary>웨이브 번호(1부터)의 설정. 범위 밖이면 마지막 웨이브.</summary>
        public Wave Get(int wave)
        {
            if (waves.Count == 0) return null;
            return waves[Mathf.Clamp(wave - 1, 0, waves.Count - 1)];
        }
    }
}

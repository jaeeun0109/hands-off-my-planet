// AI 작성 (Claude) — UFO 소환: 외계인이 나올 자리에 UFO를 띄우고, 빔을 타고 내려 보낸다.
// 팀원 EnemySpawner가 외계인을 만든 직후 Summon()을 부른다. (EnemySpawner.Spawn의 "B 추가" 줄)
// UFO 움직임과 빔은 UFO 프리팹의 클립(UFO_Summon)이 하고, 이 스크립트는
// 그 클립의 시간에 맞춰 외계인을 빔 위에서 땅까지 내려 주고, 다 끝나면 UFO를 치운다.
using System.Collections;
using HandsOffMyPlanet.Gameplay;
using HandsOffMyPlanet.VR;
using UnityEngine;

public class UfoSummoner : MonoBehaviour
{
    public static UfoSummoner Instance { get; private set; }

    [Header("UFO 프리팹")]
    public GameObject normalUfo;
    [Tooltip("비우면 보스도 일반 UFO로 내려온다")]
    public GameObject bossUfo;
    [Tooltip("UFO 프리팹 안 빔 위치 (루트 기준 경로)")]
    public string beamPath = "Flight/Beam";

    [Header("소환 소리")]
    [Tooltip("빛기둥이 내려오기 시작할 때 한 번 (landing2). 빛기둥 쪽에서 들린다")]
    public AudioClip summonSound;
    [Range(0f, 1f)] public float summonVolume = 0.5f;
    [Tooltip("이 거리(m)까지 최대 크기, maxDistance까지 줄어듦 (UfoMotion 이동 소리와 같은 값)")]
    public float minDistance = 50f;
    public float maxDistance = 400f;

    [Header("클립 시간 (UFO_Summon에 맞춤, 초)")]
    [Tooltip("빛기둥이 내려오기 시작하는 때 = 소환 소리")]
    public float beamStartAt = 1.83f;
    [Tooltip("빔이 땅까지 다 내려온 때 = 외계인이 빔 위에 나타나는 때")]
    public float beamDownAt = 2.17f;
    [Tooltip("빔을 거두기 시작하는 때 = 이 전에 외계인이 땅에 닿는다")]
    public float beamUpAt = 3.5f;
    [Tooltip("클립 전체 길이. 끝나면 UFO를 지운다")]
    public float clipLength = 5f;

    [Header("외계인 내려오기")]
    [Tooltip("빔 위에 나타날 때 크기 (원래 크기에 곱함)")]
    [Range(0.05f, 1f)] public float startSize = 0.3f;
    [Tooltip("땅에 닿기 전 여유 (초). 빔이 거둬지기 전에 내려와 있도록")]
    public float landMargin = 0.15f;

    [Header("방향")]
    [Tooltip("UFO가 들어오는 방향을 소환마다 ±몇 도 틀지 (0 = 늘 자기 자리 바로 바깥에서)")]
    public float yawJitter = 0f;

    void OnEnable() { Instance = this; }
    void OnDisable() { if (Instance == this) Instance = null; }

    /// <summary>EnemySpawner가 외계인을 만든 직후 부른다. fullScale = 외계인 원래 크기.</summary>
    public void Summon(GameObject alien, bool boss, Vector3 fullScale)
    {
        if (alien == null) return;
        var prefab = boss && bossUfo != null ? bossUfo : normalUfo;
        if (prefab == null) { alien.transform.localScale = fullScale; return; }
        StartCoroutine(Run(alien, prefab, fullScale));
    }

    IEnumerator Run(GameObject alien, GameObject prefab, Vector3 fullScale)
    {
        Transform a = alien.transform;
        var ai = alien.GetComponent<EnemyAI>();
        var grab = alien.GetComponent<EnemyGrab>();

        // 외계인은 UFO가 올 때까지 안 보이게 아주 작게, 멈춘 채로 둔다
        if (ai != null) ai.Paused = true;
        a.localScale = fullScale * 0.001f;

        // UFO: 외계인이 설 자리에, 맵 가운데를 보는 방향으로 (클립이 바깥 하늘에서 날아오게 한다)
        Quaternion rot = a.rotation;
        if (yawJitter > 0f) rot = Quaternion.AngleAxis(Random.Range(-yawJitter, yawJitter), Vector3.up) * rot;
        var ufo = Instantiate(prefab, a.position, rot, a.parent);   // 외계인과 같은 부모 = 맵이 움직여도 같이 움직임
        Transform beam = ufo.transform.Find(beamPath);
        Transform ground = ufo.transform;                           // UFO 루트 = 외계인이 설 땅

        yield return new WaitForSeconds(beamStartAt);
        PlaySummonSound(beam != null ? beam : ufo.transform);
        yield return new WaitForSeconds(Mathf.Max(0f, beamDownAt - beamStartAt));

        // 빔 위에서 땅까지 내려오기
        float dur = Mathf.Max(0.1f, beamUpAt - beamDownAt - landMargin);
        float t = 0f;
        while (t < dur && alien != null)
        {
            if (grab != null && (grab.IsHeld || grab.IsAirborne)) { a.localScale = fullScale; break; }   // 손에 잡히면 놓아 줌
            float k = t / dur;
            float e = 1f - (1f - k) * (1f - k);                      // 처음엔 빠르고 땅 가까이서 천천히
            Vector3 top = beam != null ? beam.position : ground.position;
            a.position = Vector3.Lerp(top, ground.position, e);
            a.localScale = fullScale * Mathf.Lerp(startSize, 1f, e);
            t += Time.deltaTime;
            yield return null;
        }

        if (alien != null && !(grab != null && (grab.IsHeld || grab.IsAirborne)))
        {
            a.position = ground.position;
            a.localScale = fullScale;
            if (ai != null) ai.Paused = false;                       // EnemyAI가 길 위에 올려 다시 걷게 한다
        }

        yield return new WaitForSeconds(Mathf.Max(0f, clipLength - beamUpAt + landMargin + 0.1f));
        if (ufo != null) Remove(ufo);
    }

    void PlaySummonSound(Transform at)
    {
        if (summonSound == null || at == null) return;
        var src = at.gameObject.AddComponent<AudioSource>();   // UFO와 같이 지워진다
        src.playOnAwake = false;
        src.spatialBlend = 1f;
        src.rolloffMode = AudioRolloffMode.Linear;
        src.minDistance = minDistance;
        src.maxDistance = maxDistance;
        src.PlayOneShot(summonSound, summonVolume);
    }

    // 연기는 UFO와 같이 사라지면 뚝 끊기니까, 떼어 내서 남은 연기가 다 흐려진 뒤에 지운다
    static void Remove(GameObject ufo)
    {
        var smoke = ufo.GetComponentInChildren<ParticleSystem>();
        if (smoke != null)
        {
            smoke.transform.SetParent(ufo.transform.parent, true);
            smoke.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            Destroy(smoke.gameObject, smoke.main.startLifetime.constantMax + 0.5f);
        }
        Destroy(ufo);
    }
}

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// 回復エリア。プレイヤーが指定したエリアの中にいる間、
/// 指定した秒数ごとにHPを指定量ずつ回復する。
/// エリアの指定のしかたは PlayerCamera と同じ(XZ値 / 矩形 / Listで増やせる)。
/// </summary>
public class HealZone : MonoBehaviour
{
    [Serializable]
    public class HealArea
    {
        public string name = "Area";

        [Tooltip("X方向を制限する(OFFならX方向は無限)")]
        public bool limitX = true;
        public float minX = -5f;
        public float maxX = 5f;

        [Tooltip("Z方向を制限する(OFFならZ方向は無限)")]
        public bool limitZ = true;
        public float minZ = -5f;
        public float maxZ = 5f;

        public bool Contains(float x, float z)
        {
            if (limitX && (x < Mathf.Min(minX, maxX) || x > Mathf.Max(minX, maxX))) return false;
            if (limitZ && (z < Mathf.Min(minZ, maxZ) || z > Mathf.Max(minZ, maxZ))) return false;
            return true;
        }
    }

    // エリアを見えるようにする
    [Header("エリア表示")]
    [Tooltip("エリアをシーンビューで表示するかどうか")]
    [SerializeField] bool isActiveAreaView;

    [Header("対象")]
    [SerializeField] private PlayerHealth health;

    [Header("回復")]
    [Tooltip("エリアに入ってから、何秒ごとに回復するか")]
    [SerializeField] private float healInterval = 1f;
    [Tooltip("1回で回復するHP")]
    [SerializeField] private int healAmount = 5;

    [Header("回復エリア(複数あれば、どれか1つの中にいれば回復 / 空なら回復しない)")]
    [SerializeField] private List<HealArea> areas = new List<HealArea>();

    [Header("イベント")]
    [Tooltip("回復するたびに呼ばれる(回復量)。エフェクトや音に")]
    public UnityEvent<int> onHealed;
    public UnityEvent onEnter;
    public UnityEvent onExit;

    public bool IsInside { get; private set; }

    private float timer;

    private void Update()
    {
        if (health == null || health.IsDead) return;

        Vector3 p = health.transform.position;
        bool inside = IsInsideAnyArea(p.x, p.z);

        if (inside != IsInside)
        {
            IsInside = inside;
            timer = 0f; // 入り直しは最初から数え直す
            if (inside) onEnter?.Invoke(); else onExit?.Invoke();
        }

        if (!IsInside) return;

        // HPが満タンの間は数えない(減った瞬間から interval 秒後に回復)
        if (health.Hp >= health.MaxHp)
        {
            timer = 0f;
            return;
        }

        timer += Time.deltaTime;
        if (timer >= Mathf.Max(healInterval, 0.01f))
        {
            timer -= Mathf.Max(healInterval, 0.01f);

            int before = health.Hp;
            health.Heal(healAmount);
            int healed = health.Hp - before;
            if (healed > 0) onHealed?.Invoke(healed);
        }
    }

    private bool IsInsideAnyArea(float x, float z)
    {
        foreach (var a in areas)
            if (a.Contains(x, z)) return true;
        return false;
    }

#if UNITY_EDITOR
    private void OnDrawGizmos()
    {
        if (!isActiveAreaView) return;    // ユーザーがアクティブにしていない場合は描画しない
        const float inf = 500f;
        float y = health != null ? health.transform.position.y : transform.position.y;

        foreach (var a in areas)
        {
            float x0 = a.limitX ? a.minX : -inf, x1 = a.limitX ? a.maxX : inf;
            float z0 = a.limitZ ? a.minZ : -inf, z1 = a.limitZ ? a.maxZ : inf;
            var center = new Vector3((x0 + x1) * 0.5f, y, (z0 + z1) * 0.5f);
            var size = new Vector3(Mathf.Abs(x1 - x0), 0.05f, Mathf.Abs(z1 - z0));

            Gizmos.color = new Color(1f, 0.4f, 0.7f, 0.15f);    // 塗りつぶしの色 (ピンク系)
            Gizmos.DrawCube(center, size);
            Gizmos.color = new Color(1f, 0.4f, 0.7f, 0.8f);    // ワイヤーフレームの色 (このいろはピンク系の濃い色)
            Gizmos.DrawWireCube(center, size);
        }
    }
#endif
}
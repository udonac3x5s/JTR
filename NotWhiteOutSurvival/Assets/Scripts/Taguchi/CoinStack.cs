using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 交易で得たコインを1枚ずつ指定した場所へ飛ばし、3Dモデルとして積み重ねる。
/// Pile Rootをプレイヤーの子にすれば、背中に積んだ状態で一緒に移動する。
/// </summary>
[DisallowMultipleComponent]
public class CoinStack : MonoBehaviour
{
    [Header("見た目")]
    [Tooltip("コイン1枚の3D Prefab")]
    [SerializeField] private GameObject coinPrefab;
    [Tooltip("コインを積む基準位置。プレイヤーの子でも売店の子でもOK")]
    [SerializeField] private Transform pileRoot;
    [SerializeField, Min(1)] private int columns = 3;
    [SerializeField, Min(1)] private int rows = 2;
    [Tooltip("X=横間隔, Y=1段の高さ, Z=奥行き間隔")]
    [SerializeField] private Vector3 spacing = new Vector3(0.25f, 0.06f, 0.25f);
    [Tooltip("表示する最大枚数。実際の所持枚数はこの数を超えて増える")]
    [SerializeField, Min(1)] private int maxVisibleCoins = 120;

    [Header("コインが飛ぶ演出")]
    [SerializeField, Min(0.01f)] private float flightDuration = 0.35f;
    [SerializeField, Min(0f)] private float interval = 0.04f;
    [SerializeField, Min(0f)] private float arcHeight = 0.6f;

    public int CoinCount { get; private set; }
    public event Action<int> OnCoinCountChanged;

    private struct Payment
    {
        public int count;
        public Vector3 from;
    }

    private readonly Queue<Payment> payments = new Queue<Payment>();
    private readonly List<Transform> visibleCoins = new List<Transform>();
    private Coroutine paymentRoutine;

    private void Awake()
    {
        if (pileRoot == null)
            pileRoot = transform;
    }

    /// <summary>交易の支払いを受け取る。fromからpileRootへ飛んで積まれる。</summary>
    public void ReceiveCoins(int amount, Vector3 from)
    {
        if (amount <= 0) return;

        payments.Enqueue(new Payment { count = amount, from = from });
        if (paymentRoutine == null)
            paymentRoutine = StartCoroutine(ProcessPayments());
    }

    private IEnumerator ProcessPayments()
    {
        while (payments.Count > 0)
        {
            Payment payment = payments.Dequeue();

            for (int i = 0; i < payment.count; i++)
            {
                if (coinPrefab != null && visibleCoins.Count < maxVisibleCoins)
                {
                    GameObject coin = Instantiate(coinPrefab, payment.from, Quaternion.identity);
                    MakeVisualOnly(coin);

                    Transform tr = coin.transform;
                    Quaternion startRotation = tr.rotation;
                    float time = 0f;
                    int slotIndex = visibleCoins.Count;

                    while (time < 1f)
                    {
                        time += Time.deltaTime / Mathf.Max(0.01f, flightDuration);
                        float t = Mathf.Clamp01(time);
                        Vector3 target = SlotPosition(slotIndex);
                        Vector3 position = Vector3.Lerp(payment.from, target, t);
                        position.y += 4f * arcHeight * t * (1f - t);
                        tr.position = position;
                        tr.rotation = Quaternion.Slerp(startRotation, pileRoot.rotation, t);
                        yield return null;
                    }

                    tr.SetParent(pileRoot, true);
                    tr.position = SlotPosition(slotIndex);
                    tr.rotation = pileRoot.rotation;
                    visibleCoins.Add(tr);
                }

                // 目に見える枚数の上限を超えても、内部の枚数は正しく加算
                CoinCount++;
                OnCoinCountChanged?.Invoke(CoinCount);

                if (interval > 0f)
                    yield return new WaitForSeconds(interval);
            }
        }

        paymentRoutine = null;
    }

    /// <summary>施設解放・アップグレード時に消費するためのメソッド。</summary>
    public bool TrySpendCoins(int amount)
    {
        if (amount < 0 || CoinCount < amount)
            return false;

        CoinCount -= amount;

        int desiredVisible = Mathf.Min(CoinCount, maxVisibleCoins);
        while (visibleCoins.Count > desiredVisible)
        {
            int last = visibleCoins.Count - 1;
            Transform coin = visibleCoins[last];
            visibleCoins.RemoveAt(last);
            if (coin != null) Destroy(coin.gameObject);
        }

        OnCoinCountChanged?.Invoke(CoinCount);
        return true;
    }

    private Vector3 SlotPosition(int index)
    {
        int width = Mathf.Max(1, columns);
        int depth = Mathf.Max(1, rows);
        int perLayer = width * depth;
        int level = index / perLayer;
        int inLayer = index % perLayer;
        int x = inLayer % width;
        int z = inLayer / width;

        Vector3 local = new Vector3(
            (x - (width - 1) * 0.5f) * spacing.x,
            level * spacing.y,
            (z - (depth - 1) * 0.5f) * spacing.z);
        return pileRoot.TransformPoint(local);
    }

    private static void MakeVisualOnly(GameObject obj)
    {
        foreach (Collider collider in obj.GetComponentsInChildren<Collider>(true))
            collider.enabled = false;

        foreach (Rigidbody body in obj.GetComponentsInChildren<Rigidbody>(true))
        {
            body.isKinematic = true;
            body.useGravity = false;
        }

        foreach (ItemPickup pickup in obj.GetComponentsInChildren<ItemPickup>(true))
            pickup.enabled = false;
    }
}

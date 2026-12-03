using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Common;

/// <summary>
/// 商人から受け取ったコインを指定位置に積み重ねる。
/// Playerが回収エリアに入ると、置き場のコインを1枚ずつ
/// PlayerBackStackのCoin列へ飛ばしてPlayerInventoryへ追加する。
/// </summary>
[DisallowMultipleComponent]
public class CoinStorageZone : MonoBehaviour
{
    [Header("コインの置き場所")]
    [SerializeField] private Transform pileRoot;
    [SerializeField] private GameObject coinVisualPrefab;
    [SerializeField, Min(1)] private int columns = 3;
    [SerializeField, Min(1)] private int rows = 2;
    [Tooltip("x:横の間隔 / y:1段の高さ / z:奥行きの間隔")]
    [SerializeField] private Vector3 spacing = new Vector3(0.25f, 0.06f, 0.25f);
    [SerializeField, Min(1)] private int maxVisibleCoins = 120;

    [Header("商人から置き場へ")]
    [SerializeField, Min(0.01f)] private float depositFlyDuration = 0.35f;
    [SerializeField, Min(0f)] private float depositInterval = 0.04f;
    [SerializeField, Min(0f)] private float depositArcHeight = 0.6f;

    [Header("Playerがコインを回収するエリア")]
    [Tooltip("BoxColliderを指定。Is Trigger ON推奨")]
    [SerializeField] private BoxCollider pickupArea;
    [SerializeField] private PlayerInventory playerInventory;
    [SerializeField] private PlayerBackStack playerBackStack;
    [SerializeField, Min(0.01f)] private float pickupFlyDuration = 0.3f;
    [SerializeField, Min(0f)] private float pickupInterval = 0.12f;
    [SerializeField, Min(0f)] private float pickupArcHeight = 0.5f;

    // すでに積まれていて、回収可能なコイン数。
    public int StoredCount { get; private set; }
    public int IncomingCount => incomingCount;
    public event Action<int> OnStoredCountChanged;

    private struct Payment
    {
        public int count;
        public Vector3 from;
    }

    private readonly Queue<Payment> payments = new Queue<Payment>();
    private readonly List<Transform> visibleCoins = new List<Transform>();
    private readonly Collider[] detected = new Collider[128];
    private Coroutine depositRoutine;
    private Coroutine pickupRoutine;
    private GameObject flyingDeposit;
    private GameObject flyingPickup;
    private int incomingCount;
    private bool pickupInProgress;
    private float nextPickupTime;

    private void Awake()
    {
        if (pileRoot == null)
            pileRoot = transform;
        if (playerInventory == null && playerBackStack != null)
            playerInventory = playerBackStack.GetComponent<PlayerInventory>();
        if (playerBackStack == null && playerInventory != null)
            playerBackStack = playerInventory.GetComponent<PlayerBackStack>();
    }

    private void OnEnable()
    {
        // 無効化中に受け取った報酬も、有効化時に積み直す。
        if (pileRoot != null)
            EnsureVisualCount();
    }

    private void Start()
    {
        if (pickupArea == null || playerInventory == null || playerBackStack == null)
            Debug.LogWarning(
                "CoinStorageZone: Pickup Area / Player Inventory / Player Back Stack を設定してください。",
                this);
        if (coinVisualPrefab == null)
            Debug.LogWarning(
                "CoinStorageZone: Coin Visual Prefab未設定。枚数は管理できますが見た目は出ません。",
                this);
    }

    /// <summary>注文完了時に1回呼ぶ。全部のコインを指定の場所に積む。</summary>
    public void DepositCoins(int amount, Vector3 from)
    {
        if (amount <= 0) return;

        // このオブジェクトが非アクティブでも報酬を失わない。
        if (!isActiveAndEnabled)
        {
            StoredCount += amount;
            OnStoredCountChanged?.Invoke(StoredCount);
            return;
        }

        incomingCount += amount;
        payments.Enqueue(new Payment { count = amount, from = from });
        if (depositRoutine == null)
            depositRoutine = StartCoroutine(DepositRoutine());
    }

    private IEnumerator DepositRoutine()
    {
        while (payments.Count > 0)
        {
            Payment payment = payments.Dequeue();
            for (int i = 0; i < payment.count; i++)
            {
                Transform tr = null;
                if (coinVisualPrefab != null)
                {
                    flyingDeposit = Instantiate(
                        coinVisualPrefab, payment.from, pileRoot.rotation);
                    MakeVisualOnly(flyingDeposit);
                    tr = flyingDeposit.transform;
                }

                Vector3 from = payment.from;
                float elapsed = 0f;
                while (elapsed < depositFlyDuration)
                {
                    elapsed += Time.deltaTime;
                    float t = Mathf.Clamp01(elapsed / depositFlyDuration);

                    if (tr != null)
                    {
                        int slot = Mathf.Min(visibleCoins.Count,
                            Mathf.Max(0, maxVisibleCoins - 1));
                        Vector3 target = SlotPosition(slot);
                        Vector3 p = Vector3.Lerp(from, target, t);
                        p.y += 4f * depositArcHeight * t * (1f - t);
                        tr.position = p;
                    }
                    yield return null;
                }

                // 着地した時点で置き場に1枚追加。
                StoredCount++;
                incomingCount--;

                if (tr != null)
                {
                    if (visibleCoins.Count < maxVisibleCoins)
                    {
                        tr.SetParent(pileRoot, true);
                        tr.position = SlotPosition(visibleCoins.Count);
                        tr.rotation = pileRoot.rotation;
                        visibleCoins.Add(tr);
                    }
                    else
                    {
                        Destroy(tr.gameObject);
                    }
                }
                flyingDeposit = null;
                EnsureVisualCount();
                OnStoredCountChanged?.Invoke(StoredCount);

                if (depositInterval > 0f)
                    yield return new WaitForSeconds(depositInterval);
            }
        }
        depositRoutine = null;
    }

    private void Update()
    {
        if (pickupRoutine != null || pickupInProgress ||
            StoredCount <= 0 || Time.time < nextPickupTime)
            return;

        if (IsPlayerInsidePickupArea())
        {
            pickupInProgress = true;
            pickupRoutine = StartCoroutine(PickupOne());
        }
    }

    private bool IsPlayerInsidePickupArea()
    {
        if (pickupArea == null || playerInventory == null ||
            !pickupArea.enabled || !pickupArea.gameObject.activeInHierarchy)
            return false;

        Transform t = pickupArea.transform;
        Vector3 center = t.TransformPoint(pickupArea.center);
        Vector3 s = t.lossyScale;
        Vector3 b = pickupArea.size;
        Vector3 half = new Vector3(
            Mathf.Abs(b.x * s.x) * 0.5f,
            Mathf.Abs(b.y * s.y) * 0.5f,
            Mathf.Abs(b.z * s.z) * 0.5f);

        int count = Physics.OverlapBoxNonAlloc(
            center, half, detected, t.rotation, ~0,
            QueryTriggerInteraction.Ignore);

        for (int i = 0; i < count; i++)
        {
            Collider hit = detected[i];
            if (hit != null && hit.enabled &&
                hit.GetComponentInParent<PlayerInventory>() == playerInventory)
                return true;
        }
        return false;
    }

    private IEnumerator PickupOne()
    {
        // 回収を始める時点で置き場から1枚減らす。
        StoredCount--;
        OnStoredCountChanged?.Invoke(StoredCount);

        Transform coin = null;
        if (visibleCoins.Count > 0)
        {
            int last = visibleCoins.Count - 1;
            coin = visibleCoins[last];
            visibleCoins.RemoveAt(last);
            if (coin != null)
                coin.SetParent(null, true);
        }
        else if (coinVisualPrefab != null)
        {
            flyingPickup = Instantiate(
                coinVisualPrefab, pileRoot.position, pileRoot.rotation);
            MakeVisualOnly(flyingPickup);
            coin = flyingPickup.transform;
        }

        // maxVisibleCoinsを超える在庫がある場合は、残りの見た目を補充する。
        EnsureVisualCount();

        if (coin != null)
            flyingPickup = coin.gameObject;

        Vector3 from = coin != null ? coin.position : pileRoot.position;
        float elapsed = 0f;
        while (elapsed < pickupFlyDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / pickupFlyDuration);
            Vector3 target = playerBackStack != null
                ? playerBackStack.GetNextSlotPosition(ItemType.Coin)
                : playerInventory.transform.position + Vector3.up;

            if (coin != null)
            {
                Vector3 p = Vector3.Lerp(from, target, t);
                p.y += 4f * pickupArcHeight * t * (1f - t);
                coin.position = p;
            }
            yield return null;
        }

        if (coin != null)
            Destroy(coin.gameObject);
        flyingPickup = null;

        // 背中に到着してから、既存Inventoryに1個追加。
        // PlayerBackStackのOnItemChangedがコインの見た目を作成する。
        if (playerInventory != null)
            playerInventory.AddItem(ItemType.Coin, 1);

        pickupInProgress = false;
        nextPickupTime = Time.time + pickupInterval;
        pickupRoutine = null;
    }

    private void EnsureVisualCount()
    {
        if (coinVisualPrefab == null || pileRoot == null) return;
        int wanted = Mathf.Min(StoredCount, maxVisibleCoins);

        while (visibleCoins.Count > wanted)
        {
            int last = visibleCoins.Count - 1;
            Transform tr = visibleCoins[last];
            visibleCoins.RemoveAt(last);
            if (tr != null) Destroy(tr.gameObject);
        }

        while (visibleCoins.Count < wanted)
        {
            int index = visibleCoins.Count;
            GameObject go = Instantiate(
                coinVisualPrefab, SlotPosition(index), pileRoot.rotation,
                pileRoot);
            MakeVisualOnly(go);
            visibleCoins.Add(go.transform);
        }
    }

    private Vector3 SlotPosition(int index)
    {
        int perLayer = Mathf.Max(1, columns * rows);
        int layer = index / perLayer;
        int localIndex = index % perLayer;
        int x = localIndex % Mathf.Max(1, columns);
        int z = localIndex / Mathf.Max(1, columns);
        Vector3 local = new Vector3(
            (x - (columns - 1) * 0.5f) * spacing.x,
            layer * spacing.y,
            (z - (rows - 1) * 0.5f) * spacing.z);
        return pileRoot.TransformPoint(local);
    }

    private static void MakeVisualOnly(GameObject go)
    {
        foreach (Collider c in go.GetComponentsInChildren<Collider>(true))
        {
            c.enabled = false;
            Destroy(c);
        }
        foreach (Rigidbody rb in go.GetComponentsInChildren<Rigidbody>(true))
        {
            rb.isKinematic = true;
            rb.detectCollisions = false;
            Destroy(rb);
        }
        foreach (ItemPickup item in go.GetComponentsInChildren<ItemPickup>(true))
        {
            item.enabled = false;
            Destroy(item);
        }
    }

    private void OnDisable()
    {
        StopAllCoroutines();
        depositRoutine = null;
        pickupRoutine = null;

        if (flyingDeposit != null) Destroy(flyingDeposit);
        if (flyingPickup != null) Destroy(flyingPickup);
        flyingDeposit = null;
        flyingPickup = null;

        // 停止中も取引報酬は失わない。飛行途中のコインを置き場へ戻す。
        if (incomingCount > 0)
        {
            StoredCount += incomingCount;
            incomingCount = 0;
        }
        if (pickupInProgress)
        {
            StoredCount++;
            pickupInProgress = false;
        }
        payments.Clear();
        // Inspector停止/シーン終了中に新しいGameObjectを生成しない。
        // 次のOnEnableで見た目の不足分を復元する。
        OnStoredCountChanged?.Invoke(StoredCount);
    }
}

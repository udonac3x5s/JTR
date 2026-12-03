using System;
using System.Collections.Generic;
using UnityEngine;
using Common;

/// <summary>
/// B地点の商人へ注文品を1個ずつ届け、全種類・全個数の納品完了後に
/// 報酬をCoinStorageZoneへまとめて送る。
/// 店員NPCまたはPlayerが指定の販売エリアにいる間だけ、新しい納品を開始する。
/// </summary>
[DisallowMultipleComponent]
public class MerchantTradeController : MonoBehaviour
{
    [Serializable]
    public class StockSetting
    {
        public ItemType itemType;
        public ItemTransferZone stockZone;
        [Min(0)] public int price = 2;
    }

    [Header("販売する在庫")]
    [SerializeField] private List<StockSetting> stocks = new List<StockSetting>();

    [Header("商人NPCが並ぶ場所")]
    [SerializeField] private Transform pointB;
    [SerializeField, Min(0.1f)] private float customerSearchRadius = 2f;

    [Header("販売エリア（ここに店員NPCまたはPlayerが必要）")]
    [Tooltip("販売エリア用BoxCollider。Is TriggerをONにする")]
    [SerializeField] private BoxCollider tradeArea;
    [Tooltip("Playerの既存PlayerInventory。Playerによる接客の判定に使用")]
    [SerializeField] private PlayerInventory playerInventory;
    [Tooltip("店員NPCのルートTransform。シーン上にいる店員を登録する")]
    [SerializeField] private List<Transform> clerkActors = new List<Transform>();
    [Tooltip("生成式の店員NPCを使う場合は、店員専用Layerを設定してここに指定する。商人NPCのLayerは含めない")]
    [SerializeField] private LayerMask clerkLayers = 0;

    [Header("商品受け渡し")]
    [SerializeField] private float deliveryHeight = 1.3f;
    [SerializeField, Min(0.01f)] private float deliveryInterval = 0.15f;
    [SerializeField, Min(0.1f)] private float transferTimeout = 10f;

    [Header("報酬のコイン置き場")]
    [SerializeField] private CoinStorageZone coinStorage;
    [Tooltip("商人の足元から何m上でコインの飛行演出を始めるか")]
    [SerializeField] private float coinSpawnHeight = 1.3f;

    // 旧コードから呼ばれている場合の互換性を残す（Playerが持っている枚数）。
    public int Money => playerInventory != null
        ? playerInventory.GetCount(ItemType.Coin) : 0;

    private readonly Collider[] areaHits = new Collider[128];
    private CustomerMoveTest currentCustomer;
    private CustomerMoveTest saleCustomer;
    private int saleTotal;

    private CustomerMoveTest pendingCustomer;
    private ItemTransferZone pendingZone;
    private ItemType pendingType;
    private int pendingPrice;

    private float nextSearchTime;
    private float nextDeliveryTime;
    private float pendingTimeoutTime;

    private void Start()
    {
        if (pointB == null || tradeArea == null || coinStorage == null)
        {
            Debug.LogError(
                "MerchantTradeController: Point B / Trade Area / Coin Storage を設定してください。取引を停止します。",
                this);
            enabled = false;
        }
    }

    private void Update()
    {
        // すでに飛んでいる商品は、スタッフが離れても着地まで処理する。
        // ただしスタッフ不在の間、新しい商品は送らない。
        if (pendingZone != null)
        {
            if (Time.time >= pendingTimeoutTime)
            {
                Debug.LogWarning(
                    "商品の到着がタイムアウトしました。Stock Zoneと他のThrowItems呼び出しを確認してください。",
                    this);
                ClearPending();
            }
            return;
        }

        if (Time.time < nextDeliveryTime || !HasAvailableStaff())
            return;

        if (currentCustomer == null ||
            !currentCustomer.IsWaitingAtB || currentCustomer.hasReceivedItem)
        {
            currentCustomer = null;
            if (Time.time < nextSearchTime) return;
            nextSearchTime = Time.time + 0.2f;
            currentCustomer = FindWaitingCustomer();
        }

        if (currentCustomer == null)
            return;

        // 別の商人に切り替わったら、前の未完了注文は清算しない。
        if (saleCustomer != currentCustomer)
        {
            saleCustomer = currentCustomer;
            saleTotal = 0;
        }

        TrySendNextItem(currentCustomer);
    }

    private bool HasAvailableStaff()
    {
        if (tradeArea == null || !tradeArea.enabled ||
            !tradeArea.gameObject.activeInHierarchy)
            return false;

        Transform t = tradeArea.transform;
        Vector3 center = t.TransformPoint(tradeArea.center);
        Vector3 scale = t.lossyScale;
        Vector3 size = tradeArea.size;
        Vector3 half = new Vector3(
            Mathf.Abs(size.x * scale.x) * 0.5f,
            Mathf.Abs(size.y * scale.y) * 0.5f,
            Mathf.Abs(size.z * scale.z) * 0.5f);

        int count = Physics.OverlapBoxNonAlloc(
            center, half, areaHits, t.rotation,
            ~0, QueryTriggerInteraction.Ignore);

        for (int i = 0; i < count; i++)
        {
            Collider hit = areaHits[i];
            if (hit == null || !hit.enabled) continue;

            // Player本人、あるいはPlayerの子Collider
            if (playerInventory != null &&
                hit.GetComponentInParent<PlayerInventory>() == playerInventory)
                return true;

            // Inspectorで個別指定した店員NPC
            foreach (Transform clerk in clerkActors)
            {
                if (clerk != null && clerk.gameObject.activeInHierarchy &&
                    hit.transform.IsChildOf(clerk))
                    return true;
            }

            // ランタイム生成される店員NPC専用Layer。
            // モデルの子ColliderだけがDefault Layerでも、親の店員Layerで判定できる。
            Transform candidate = hit.transform;
            while (candidate != null)
            {
                int layerBit = 1 << candidate.gameObject.layer;
                if ((clerkLayers.value & layerBit) != 0)
                    return true;
                candidate = candidate.parent;
            }
        }
        return false;
    }

    private CustomerMoveTest FindWaitingCustomer()
    {
        CustomerMoveTest nearest = null;
        float bestDistance = customerSearchRadius * customerSearchRadius;
        CustomerMoveTest[] customers = FindObjectsOfType<CustomerMoveTest>();

        foreach (CustomerMoveTest customer in customers)
        {
            if (customer == null || !customer.IsWaitingAtB ||
                customer.hasReceivedItem)
                continue;

            float dist = (customer.transform.position - pointB.position).sqrMagnitude;
            if (dist <= bestDistance)
            {
                bestDistance = dist;
                nearest = customer;
            }
        }
        return nearest;
    }

    private void TrySendNextItem(CustomerMoveTest customer)
    {
        foreach (CustomerMoveTest.OrderItem order in customer.CurrentOrder)
        {
            if (order == null || order.RemainingCount <= 0)
                continue;

            StockSetting stock = FindStock(order.itemType);
            if (stock == null || stock.stockZone == null ||
                stock.stockZone.ReceivedCount <= 0)
                continue;

            pendingCustomer = customer;
            pendingZone = stock.stockZone;
            pendingType = stock.itemType;
            pendingPrice = stock.price;
            pendingTimeoutTime = Time.time + transferTimeout;
            pendingZone.OnThrowArrived += OnItemArrived;

            Vector3 target = customer.transform.position +
                Vector3.up * deliveryHeight;
            pendingZone.ThrowItems(0, 1, target, stock.itemType);
            return;
        }
        // どれかの在庫が不足していれば、注文はそのままで補充を待つ。
    }

    private StockSetting FindStock(ItemType type)
    {
        foreach (StockSetting stock in stocks)
            if (stock != null && stock.itemType == type)
                return stock;
        return null;
    }

    private void OnItemArrived(ItemType type, Transform visual)
    {
        if (pendingZone == null || type != pendingType)
            return;

        CustomerMoveTest customer = pendingCustomer;
        int unitPrice = pendingPrice;
        ClearPending();

        if (customer != null && customer.IsWaitingAtB &&
            !customer.hasReceivedItem)
        {
            int accepted = customer.TryDeliverItem(type, 1);
            if (accepted > 0)
            {
                // 途中の1個ごとには払わず、注文の代金を累積する。
                if (saleCustomer != customer)
                {
                    saleCustomer = customer;
                    saleTotal = 0;
                }
                saleTotal += unitPrice * accepted;

                // TryDeliverItem()は全注文がそろった時だけ
                // hasReceivedItem=trueにする。
                if (customer.hasReceivedItem)
                {
                    Vector3 from = customer.transform.position +
                        Vector3.up * coinSpawnHeight;
                    coinStorage.DepositCoins(saleTotal, from);
                    Debug.Log(
                        $"注文完了：{customer.name} / コイン {saleTotal} 枚を置き場へ送金",
                        this);
                    saleTotal = 0;
                    saleCustomer = null;
                    currentCustomer = null;
                }
            }
        }

        nextDeliveryTime = Time.time + deliveryInterval;
    }

    private void ClearPending()
    {
        if (pendingZone != null)
            pendingZone.OnThrowArrived -= OnItemArrived;

        pendingZone = null;
        pendingCustomer = null;
        pendingPrice = 0;
    }

    // 以前のAPI互換：消費するのは置き場ではなくPlayerが回収済みのコイン。
    public bool TrySpendMoney(int amount)
    {
        return playerInventory != null &&
            playerInventory.RemoveItem(ItemType.Coin, amount);
    }

    private void OnDisable()
    {
        ClearPending();
    }
}

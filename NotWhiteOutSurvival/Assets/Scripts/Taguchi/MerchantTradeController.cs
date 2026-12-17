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
    [Tooltip("商品の発送間隔（到着を待たずに、この間隔で次を発送）")]
    [SerializeField, Min(0.01f)] private float deliveryInterval = 0.06f;
    [Tooltip("同時に飛んでよい最大個数")]
    [SerializeField, Range(1, 32)] private int maxInFlight = 8;
    [Tooltip("商品が到着しないときだけ使う異常検知の秒数。納品速度には影響しません")]
    [SerializeField, Min(0.1f)] private float transferTimeout = 3f;

    [Header("報酬のコイン置き場")]
    [SerializeField] private CoinStorageZone coinStorage;
    [Tooltip("商人の足元から何m上でコインの飛行演出を始めるか")]
    [SerializeField] private float coinSpawnHeight = 1.3f;

    [Header("特別商人（通常側はOFFのまま）")]
    [SerializeField] private bool specialTradeOnly = false;
    [SerializeField, Min(0)] private int specialBonusCoins = 0;

    // 成功した注文1回につき1回だけ発火。納品1個ごとには発火しない。
    public event Action<CustomerMoveTest> TradeCompleted;

    // 通常/特別の2つのControllerが同じ在庫を同時にThrowしないためのロック。
    private static readonly Dictionary<ItemTransferZone, MerchantTradeController>
        stockDeliveryOwners =
        new Dictionary<ItemTransferZone, MerchantTradeController>();

    // 1個ごとに専用の到着コールバックを持たせる。
    // ItemTransferZone.OnThrowArrived（他のThrowItemsとも共有される通知）には依存しない。
    private sealed class DeliveryTicket
    {
        public CustomerMoveTest customer;
        public ItemTransferZone stockZone;
        public ItemType type;
        public int unitPrice;
        public float timeoutAt;
    }

    private readonly List<DeliveryTicket> inFlight = new List<DeliveryTicket>();

    private CustomerMoveTest specialTargetCustomer;
    private float specialDeadline = float.PositiveInfinity;

    public void AssignSpecialCustomer(CustomerMoveTest target, float deadline)
    {
        specialTradeOnly = true;
        CancelSpecialCustomer();
        specialTargetCustomer = target;
        specialDeadline = deadline;
    }

    public void CancelSpecialCustomer()
    {
        // 飛んでいる商品は止めない。
        // 到着時に「キャンセル後」の商品と判断して注文/報酬に計上しない。
        specialTargetCustomer = null;
        specialDeadline = float.PositiveInfinity;
        saleTotal = 0;
        saleCustomer = null;
        currentCustomer = null;
    }

    // 以前のAPIとの互換性（Playerが回収済みのコイン所持枚数）。
    public int Money => playerInventory != null
        ? playerInventory.GetCount(ItemType.Coin) : 0;

    private readonly Collider[] areaHits = new Collider[128];
    private CustomerMoveTest currentCustomer;
    private CustomerMoveTest saleCustomer;
    private int saleTotal;

    private float nextSearchTime;
    private float nextDeliveryTime;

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
        CheckDeliveryTimeouts();

        // 特別交易は指定NPCかつ制限時間内でしか新しい発送をしない。
        if (specialTradeOnly &&
            (specialTargetCustomer == null || Time.time >= specialDeadline))
            return;

        // 複数個を同時に飛ばせるが、送信数には上限を設ける。
        if (inFlight.Count >= maxInFlight ||
            Time.time < nextDeliveryTime || !HasAvailableStaff())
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

        // 前の顧客から切り替わったら、前の未完了注文の売上を引き継がない。
        if (saleCustomer != currentCustomer)
        {
            saleCustomer = currentCustomer;
            saleTotal = 0;
        }

        TrySendNextItem(currentCustomer);
    }

    private void CheckDeliveryTimeouts()
    {
        for (int i = inFlight.Count - 1; i >= 0; i--)
        {
            DeliveryTicket ticket = inFlight[i];
            if (Time.time < ticket.timeoutAt)
                continue;

            Debug.LogWarning(
                $"商品到着タイムアウト：{ticket.type} / {ticket.stockZone?.name}。 " +
                "ItemTransferZoneのThrow Move Duration、" +
                "非アクティブ化、Prefabの消滅を確認してください。",
                this);
            inFlight.RemoveAt(i);
            ReleaseStockIfUnused(ticket.stockZone);
        }
    }

    private int ReservedCount(CustomerMoveTest customer, ItemType type)
    {
        int count = 0;
        foreach (DeliveryTicket ticket in inFlight)
            if (ticket.customer == customer && ticket.type == type)
                count++;
        return count;
    }

    private void ReleaseStockIfUnused(ItemTransferZone zone)
    {
        if (zone == null) return;
        foreach (DeliveryTicket ticket in inFlight)
            if (ticket.stockZone == zone)
                return;

        MerchantTradeController owner;
        if (stockDeliveryOwners.TryGetValue(zone, out owner) && owner == this)
            stockDeliveryOwners.Remove(zone);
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
        if (specialTradeOnly)
        {
            if (specialTargetCustomer == null ||
                !specialTargetCustomer.IsSpecialTrade ||
                !specialTargetCustomer.IsWaitingAtB ||
                specialTargetCustomer.hasReceivedItem)
                return null;

            return Vector3.Distance(
                specialTargetCustomer.transform.position,
                pointB.position) <= customerSearchRadius
                ? specialTargetCustomer : null;
        }

        CustomerMoveTest nearest = null;
        float bestDistance = customerSearchRadius * customerSearchRadius;
        CustomerMoveTest[] customers = FindObjectsOfType<CustomerMoveTest>();

        foreach (CustomerMoveTest customer in customers)
        {
            if (customer == null || customer.IsSpecialTrade ||
                !customer.IsWaitingAtB || customer.hasReceivedItem)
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
            if (order == null || order.RemainingCount <= ReservedCount(customer, order.itemType))
                continue;

            StockSetting stock = FindStock(order.itemType);
            if (stock == null || stock.stockZone == null ||
                stock.stockZone.ReceivedCount <= 0)
                continue;

            MerchantTradeController owner;
            if (stockDeliveryOwners.TryGetValue(stock.stockZone, out owner)
                && owner != null && owner != this)
                continue;

            // 予約を先に確保するので、まだ到着していない分を二重発送しない。
            DeliveryTicket ticket = new DeliveryTicket
            {
                customer = customer,
                stockZone = stock.stockZone,
                type = stock.itemType,
                unitPrice = stock.price,
                timeoutAt = Time.time + transferTimeout
            };

            inFlight.Add(ticket);
            stockDeliveryOwners[stock.stockZone] = this;

            Vector3 target = customer.transform.position +
                Vector3.up * deliveryHeight;

            // 専用コールバックを1枚ずつ渡すため、別スクリプトのThrowItemsと通知が混ざらない。
            bool started = stock.stockZone.TryThrowOneForTrade(
                stock.itemType, target,
                arrivedType => OnTradeItemArrived(ticket, arrivedType));

            if (!started)
            {
                inFlight.Remove(ticket);
                ReleaseStockIfUnused(stock.stockZone);
                continue;
            }

            nextDeliveryTime = Time.time + deliveryInterval;
            return;
        }
        // 在庫がない種類があれば、その注文は補充待ちのまま。
    }

    private StockSetting FindStock(ItemType type)
    {
        foreach (StockSetting stock in stocks)
            if (stock != null && stock.itemType == type)
                return stock;
        return null;
    }

    private void OnTradeItemArrived(DeliveryTicket ticket, ItemType type)
    {
        // タイムアウト済み/キャンセル後の古い通知は無視する。
        if (!inFlight.Remove(ticket))
            return;

        ReleaseStockIfUnused(ticket.stockZone);

        if (type != ticket.type)
        {
            Debug.LogWarning($"到着種類が一致しません：{ticket.type} / {type}", this);
            return;
        }

        // 特別交易が制限時間切れになった場合は報酬に加算しない。
        if (specialTradeOnly &&
            (ticket.customer != specialTargetCustomer ||
             Time.time >= specialDeadline))
            return;

        CustomerMoveTest customer = ticket.customer;
        if (customer == null || !customer.IsWaitingAtB || customer.hasReceivedItem)
            return;

        int accepted = customer.TryDeliverItem(type, 1);
        if (accepted <= 0)
            return;

        if (saleCustomer != customer)
        {
            saleCustomer = customer;
            saleTotal = 0;
        }

        saleTotal += ticket.unitPrice * accepted;

        if (customer.hasReceivedItem)
        {
            Vector3 from = customer.transform.position +
                Vector3.up * coinSpawnHeight;
            int reward = saleTotal +
                (specialTradeOnly ? specialBonusCoins : 0);

            coinStorage.DepositCoins(reward, from);
            Debug.Log(
                $"注文完了：{customer.name} / コイン {reward} 枚を置き場へ送金",
                this);

            saleTotal = 0;
            saleCustomer = null;
            currentCustomer = null;
            TradeCompleted?.Invoke(customer);
        }
    }

    // 以前のAPI互換：消費するのは置き場ではなくPlayerが回収済みのコイン。
    public bool TrySpendMoney(int amount)
    {
        return playerInventory != null &&
            playerInventory.RemoveItem(ItemType.Coin, amount);
    }

    private void OnDisable()
    {
        // CoroutineはItemTransferZone側で動いているので、こちらが無効になった場合
        // 以後の到着コールバックでは注文の計上を行わない。
        var zones = new HashSet<ItemTransferZone>();
        foreach (DeliveryTicket ticket in inFlight)
            if (ticket.stockZone != null)
                zones.Add(ticket.stockZone);

        inFlight.Clear();
        foreach (ItemTransferZone zone in zones)
            ReleaseStockIfUnused(zone);
    }
}

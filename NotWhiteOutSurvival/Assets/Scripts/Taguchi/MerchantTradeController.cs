using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Common;

/// <summary>
/// ItemTransferZoneから商人へ注文品を1個ずつ届ける。
/// 納品が成立すると商人からプレイヤーへコインが飛び、
/// PlayerInventoryにCoinが加わる。PlayerBackStackが背中の表示を行う。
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

    [Header("商人の受け渡し地点")]
    [SerializeField] private Transform pointB;
    [SerializeField, Min(0.1f)] private float customerSearchRadius = 2f;

    [Header("商品受け渡し")]
    [SerializeField] private float deliveryHeight = 1.3f;
    [SerializeField, Min(0.01f)] private float deliveryInterval = 0.15f;
    [SerializeField, Min(0.1f)] private float transferTimeout = 10f;

    [Header("コインの受け取り先：Playerの既存コンポーネント")]
    [SerializeField] private PlayerInventory playerInventory;
    [SerializeField] private PlayerBackStack playerBackStack;

    [Header("コインが飛ぶ演出")]
    [Tooltip("コインの3D Prefab。空なら演出なしで所持数だけ増やす")]
    [SerializeField] private GameObject coinVisualPrefab;
    [SerializeField, Min(0f)] private float coinSpawnHeight = 1.3f;
    [SerializeField, Min(0.01f)] private float coinFlyDuration = 0.35f;
    [SerializeField, Min(0f)] private float coinInterval = 0.04f;
    [SerializeField, Min(0f)] private float coinArcHeight = 0.6f;

    public int Money => playerInventory != null
        ? playerInventory.GetCount(ItemType.Coin) : 0;

    private CustomerMoveTest currentCustomer;
    private CustomerMoveTest pendingCustomer;
    private ItemTransferZone pendingZone;
    private ItemType pendingType;
    private int pendingPrice;
    private float nextSearchTime;
    private float nextDeliveryTime;
    private float pendingTimeoutTime;

    private struct CoinPayment
    {
        public int count;
        public Vector3 origin;
    }

    private readonly Queue<CoinPayment> coinPayments = new Queue<CoinPayment>();
    private Coroutine coinRoutine;
    private GameObject flyingCoin;
    private int unpaidCoins;

    private void Awake()
    {
        // 一方が指定されていれば、もう一方を同じPlayerから探す。
        if (playerInventory == null && playerBackStack != null)
            playerInventory = playerBackStack.GetComponent<PlayerInventory>();
        if (playerBackStack == null && playerInventory != null)
            playerBackStack = playerInventory.GetComponent<PlayerBackStack>();
    }

    private void Start()
    {
        if (playerInventory == null)
            Debug.LogError("MerchantTradeController: Player Inventoryを設定してください。", this);
    }

    private void Update()
    {
        if (pendingZone != null)
        {
            if (Time.time >= pendingTimeoutTime)
            {
                Debug.LogWarning("商品が到着しませんでした。Stock Zoneを確認してください。", this);
                ClearPending();
            }
            return;
        }

        if (Time.time < nextDeliveryTime) return;

        if (currentCustomer == null ||
            !currentCustomer.IsWaitingAtB ||
            currentCustomer.hasReceivedItem)
        {
            currentCustomer = null;
            if (Time.time < nextSearchTime) return;
            nextSearchTime = Time.time + 0.2f;
            currentCustomer = FindWaitingCustomer();
        }

        if (currentCustomer != null)
            TrySendNextItem(currentCustomer);
    }

    private CustomerMoveTest FindWaitingCustomer()
    {
        if (pointB == null) return null;

        CustomerMoveTest nearest = null;
        float bestDistance = customerSearchRadius * customerSearchRadius;
        CustomerMoveTest[] customers = FindObjectsOfType<CustomerMoveTest>();

        foreach (CustomerMoveTest customer in customers)
        {
            if (!customer.IsWaitingAtB || customer.hasReceivedItem)
                continue;

            float distance = (customer.transform.position - pointB.position).sqrMagnitude;
            if (distance <= bestDistance)
            {
                bestDistance = distance;
                nearest = customer;
            }
        }
        return nearest;
    }

    private void TrySendNextItem(CustomerMoveTest customer)
    {
        foreach (CustomerMoveTest.OrderItem order in customer.CurrentOrder)
        {
            if (order == null || order.RemainingCount <= 0) continue;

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

            Vector3 position = customer.transform.position + Vector3.up * deliveryHeight;
            pendingZone.ThrowItems(0, 1, position, stock.itemType);
            return;
        }
        // 注文に必要なアイテムの在庫がなければ補充待ち。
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
        if (pendingZone == null || type != pendingType) return;

        CustomerMoveTest customer = pendingCustomer;
        int unitPrice = pendingPrice;
        ClearPending();

        if (customer != null && customer.IsWaitingAtB && !customer.hasReceivedItem)
        {
            int accepted = customer.TryDeliverItem(type, 1);
            if (accepted > 0)
            {
                int payment = unitPrice * accepted;
                Vector3 origin = customer.transform.position + Vector3.up * coinSpawnHeight;
                ReceivePayment(payment, origin);
                Debug.Log($"販売成立：{type} x{accepted} / コイン {payment} 枚", this);
            }
        }

        nextDeliveryTime = Time.time + deliveryInterval;
    }

    private void ReceivePayment(int amount, Vector3 origin)
    {
        if (amount <= 0) return;

        if (playerInventory == null)
        {
            Debug.LogError("報酬を受け取れません。Player Inventoryが未設定です。", this);
            return;
        }

        // 見た目の設定がない場合もコインを失わない。
        if (coinVisualPrefab == null || playerBackStack == null)
        {
            playerInventory.AddItem(ItemType.Coin, amount);
            return;
        }

        unpaidCoins += amount;
        coinPayments.Enqueue(new CoinPayment { count = amount, origin = origin });
        if (coinRoutine == null)
            coinRoutine = StartCoroutine(FlyCoins());
    }

    private IEnumerator FlyCoins()
    {
        while (coinPayments.Count > 0)
        {
            CoinPayment payment = coinPayments.Dequeue();
            for (int i = 0; i < payment.count; i++)
            {
                flyingCoin = Instantiate(coinVisualPrefab, payment.origin, Quaternion.identity);
                MakeVisualOnly(flyingCoin);
                Transform tr = flyingCoin.transform;
                float elapsed = 0f;
                Vector3 start = payment.origin;

                while (elapsed < coinFlyDuration)
                {
                    elapsed += Time.deltaTime;
                    float t = Mathf.Clamp01(elapsed / coinFlyDuration);
                    Vector3 target = playerBackStack.GetNextSlotPosition(ItemType.Coin);
                    Vector3 position = Vector3.Lerp(start, target, t);
                    position.y += 4f * coinArcHeight * t * (1f - t);
                    tr.position = position;
                    yield return null;
                }

                Destroy(flyingCoin);
                flyingCoin = null;

                // 到着時点で1枚追加 -> PlayerBackStackが自動で見た目を積む。
                playerInventory.AddItem(ItemType.Coin, 1);
                unpaidCoins--;

                if (coinInterval > 0f)
                    yield return new WaitForSeconds(coinInterval);
            }
        }
        coinRoutine = null;
    }

    private static void MakeVisualOnly(GameObject go)
    {
        foreach (Collider collider in go.GetComponentsInChildren<Collider>(true))
        {
            collider.enabled = false;
            Destroy(collider);
        }
        foreach (Rigidbody body in go.GetComponentsInChildren<Rigidbody>(true))
        {
            body.isKinematic = true;
            body.detectCollisions = false;
            Destroy(body);
        }
        foreach (ItemPickup pickup in go.GetComponentsInChildren<ItemPickup>(true))
        {
            pickup.enabled = false;
            Destroy(pickup);
        }
    }

    private void ClearPending()
    {
        if (pendingZone != null)
            pendingZone.OnThrowArrived -= OnItemArrived;
        pendingZone = null;
        pendingCustomer = null;
        pendingPrice = 0;
    }

    public bool TrySpendMoney(int amount)
    {
        return playerInventory != null &&
            playerInventory.RemoveItem(ItemType.Coin, amount);
    }

    private void OnDisable()
    {
        ClearPending();
        if (coinRoutine != null)
        {
            StopCoroutine(coinRoutine);
            coinRoutine = null;
        }
        if (flyingCoin != null)
        {
            Destroy(flyingCoin);
            flyingCoin = null;
        }
        coinPayments.Clear();
        // スクリプトが停止しても、まだ飛んでいない報酬は失わない。
        if (unpaidCoins > 0 && playerInventory != null)
            playerInventory.AddItem(ItemType.Coin, unpaidCoins);
        unpaidCoins = 0;
    }
}

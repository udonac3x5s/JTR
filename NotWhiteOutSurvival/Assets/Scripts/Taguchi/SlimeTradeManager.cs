using Common;
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using static SlimeTradeManager;

/// <summary>
/// 通常取引の成功回数が指定数に達すると、別ルートの特別商人を生成。
/// 特別商人が交易場所に到着してから制限時間を計測する。
/// 通常商人の待機列には参加しない。
/// </summary>
[DisallowMultipleComponent]
public class SlimeTradeManager : MonoBehaviour
{
    [Serializable]
    public class SlimeOrderSetting
    {
        public ItemType itemType = ItemType.Wood;
        [Min(1)] public int requiredCount = 5;
    }

    [Header("通常交易と特別交易の管理")]
    [SerializeField] private MerchantTradeController normalTradeController;
    [SerializeField] private MerchantTradeController slimeTradeController;

    [Header("出現条件")]
    [SerializeField, Min(1)] private int requiredNormalTradeSuccesses = 5;
    [Tooltip("ONなら指定回数ごとに繰り返し出現。OFFなら最初の1回だけ")]
    [SerializeField] private bool repeatSpecialTrade = true;

    [Header("特別商人と専用ルート")]
    [Tooltip("通常商人のPrefab Variantなど。CustomerMoveTestが必要")]
    [SerializeField] private CustomerMoveTest slimeMerchantPrefab;
    [SerializeField] private Transform slimeSpawnPoint;
    [SerializeField] private Transform slimeTradePoint;
    [SerializeField] private Transform slimeExitPoint;

    [Header("特別注文（固定の必要個数）")]
    [SerializeField] private List<SlimeOrderSetting> slimeOrders =
        new List<SlimeOrderSetting>
        {
            new SlimeOrderSetting { itemType = ItemType.Wood, requiredCount = 5 },
            new SlimeOrderSetting { itemType = ItemType.Meat, requiredCount = 3 }
        };

    [Header("特別交易だけの制限時間")]
    [SerializeField, Min(1f)] private float timeLimitSeconds = 60f;
    [Tooltip("英数字だけで表示可能。Screen Space CanvasのTMP Textなど")]
    [SerializeField] private TMP_Text timerText;
    [Tooltip("特別エリアの金色床・看板・光など。未設定でも動作")]
    [SerializeField] private GameObject slimeAreaVisual;

    private int normalSuccessCount;
    private bool alreadySpawned;

    private CustomerMoveTest activeSpecialCustomer;
    private bool timerRunning;
    private bool leaving;
    private float deadline;

    public int NormalSuccessCount => normalSuccessCount;
    public bool IsSpecialTradeActive => activeSpecialCustomer != null;
    public float TimeRemaining =>
        timerRunning ? Mathf.Max(0f, deadline - Time.time) : 0f;

    private void OnEnable()
    {
        if (normalTradeController != null)
            normalTradeController.TradeCompleted += OnNormalTradeCompleted;

        if (slimeTradeController != null)
            slimeTradeController.TradeCompleted += OnSpecialTradeCompleted;
    }

    private void OnDisable()
    {
        if (normalTradeController != null)
            normalTradeController.TradeCompleted -= OnNormalTradeCompleted;

        if (slimeTradeController != null)
            slimeTradeController.TradeCompleted -= OnSpecialTradeCompleted;

        if (slimeTradeController != null)
            slimeTradeController.CancelSpecialCustomer();
    }

    private void Start()
    {
        if (normalTradeController == null ||
            slimeTradeController == null ||
            normalTradeController == slimeTradeController ||
            slimeMerchantPrefab == null ||
            slimeSpawnPoint == null ||
            slimeTradePoint == null ||
            slimeExitPoint == null)
        {
            Debug.LogError(
                "SlimeTradeManager: 通常/特別Trader、Prefab、Spawn/Trade/Exitを確認してください。",
                this);
            enabled = false;
            return;
        }

        if (slimeAreaVisual != null)
            slimeAreaVisual.SetActive(false);

        if (timerText != null)
            timerText.gameObject.SetActive(false);
    }

    private void Update()
    {
        if (activeSpecialCustomer == null)
        {
            // NPCがいない間に通常取引が閾値を超えた場合も出現する。
            TrySpawnSpecialCustomer();
            return;
        }

        if (leaving)
        {
            // 交易成功または失敗後はC地点へ歩いてから消える。
            if (Vector3.Distance(
                    activeSpecialCustomer.transform.position,
                    slimeExitPoint.position) < 0.06f)
            {
                Destroy(activeSpecialCustomer.gameObject);
                activeSpecialCustomer = null;
                leaving = false;

                if (slimeAreaVisual != null)
                    slimeAreaVisual.SetActive(false);

                if (timerText != null)
                    timerText.gameObject.SetActive(false);
            }
            return;
        }

        // 出現→移動中にはタイマーを減らさない。
        if (!timerRunning)
        {
            if (!activeSpecialCustomer.IsWaitingAtB)
                return;

            deadline = Time.time + Mathf.Max(1f, timeLimitSeconds);
            timerRunning = true;
            slimeTradeController.AssignSpecialCustomer(
                activeSpecialCustomer, deadline);
        }

        // 商品着地のイベント側でも時刻をチェックしている。
        if (Time.time >= deadline)
        {
            FailSpecialTrade();
            return;
        }

        if (timerText != null)
        {
            timerText.gameObject.SetActive(true);

            int seconds = Mathf.CeilToInt(deadline - Time.time);
            int minutes = seconds / 60;
            int sec = seconds % 60;
            timerText.text = string.Format(
                "SPECIAL {0:00}:{1:00}", minutes, sec);
        }
    }

    private void OnNormalTradeCompleted(CustomerMoveTest customer)
    {
        // 普通の商人が注文をすべて受け取った場合だけカウント。
        if (customer == null || customer.IsSpecialTrade)
            return;

        if (!repeatSpecialTrade && alreadySpawned)
            return;

        normalSuccessCount++;
        TrySpawnSpecialCustomer();
    }

    private void TrySpawnSpecialCustomer()
    {
        if (activeSpecialCustomer != null ||
            normalSuccessCount < requiredNormalTradeSuccesses ||
            (!repeatSpecialTrade && alreadySpawned))
            return;

        var orderList = new List<CustomerMoveTest.OrderItem>();

        foreach (SlimeOrderSetting entry in slimeOrders)
        {
            if (entry == null || entry.requiredCount <= 0 ||
                entry.itemType == ItemType.Coin)
                continue;

            // 同じItemTypeの設定が複数ある場合は1種類にまとめる。
            CustomerMoveTest.OrderItem old = orderList.Find(
                x => x.itemType == entry.itemType);
            if (old != null)
                old.requiredCount += entry.requiredCount;
            else
                orderList.Add(new CustomerMoveTest.OrderItem(
                    entry.itemType, entry.requiredCount));
        }

        if (orderList.Count == 0)
        {
            Debug.LogWarning(
                "SlimeTradeManager: 特別注文を1種類以上設定してください。",
                this);
            return;
        }

        activeSpecialCustomer = Instantiate(
            slimeMerchantPrefab,
            slimeSpawnPoint.position,
            slimeSpawnPoint.rotation);

        activeSpecialCustomer.InitializeSpecialTrade(
            slimeSpawnPoint,
            slimeTradePoint,
            slimeExitPoint,
            orderList);

        alreadySpawned = true;
        normalSuccessCount = 0;
        timerRunning = false;
        leaving = false;

        if (slimeAreaVisual != null)
            slimeAreaVisual.SetActive(true);

        if (timerText != null)
        {
            timerText.gameObject.SetActive(true);
            timerText.text = "SPECIAL ARRIVING";
        }

        Debug.Log("スライムが登場しました。", this);
    }

    private void OnSpecialTradeCompleted(CustomerMoveTest customer)
    {
        if (customer == null || customer != activeSpecialCustomer ||
            !timerRunning || Time.time >= deadline)
            return;

        timerRunning = false;
        leaving = true;
        slimeTradeController.CancelSpecialCustomer();

        if (timerText != null)
            timerText.text = "SPECIAL SUCCESS";

        Debug.Log("特別交易成功。", this);
        // CustomerMoveTestが自動的にB→Cへ移動する。
    }

    private void FailSpecialTrade()
    {
        if (activeSpecialCustomer == null || leaving)
            return;

        // 飛行途中の商品もこれ以降は成功判定にしない。
        slimeTradeController.CancelSpecialCustomer();
        activeSpecialCustomer.AbortSpecialTrade();

        timerRunning = false;
        leaving = true;

        if (timerText != null)
            timerText.text = "TIME UP";

        Debug.Log("特別交易失敗：時間切れ。報酬は発生しません。", this);
    }

    // Inspectorのコンテキストメニューから出現をテスト可能。
    [ContextMenu("テスト：通常交易1回成功として加算")]
    public void DebugAddNormalSuccess()
    {
        if (!Application.isPlaying)
        {
            Debug.LogWarning("Playモードで実行してください。", this);
            return;
        }

        normalSuccessCount++;
        TrySpawnSpecialCustomer();
    }

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        if (slimeSpawnPoint == null ||
            slimeTradePoint == null ||
            slimeExitPoint == null)
            return;

        Gizmos.color = new Color(1f, 0.72f, 0.15f, 1f);
        Gizmos.DrawLine(
            slimeSpawnPoint.position, slimeTradePoint.position);
        Gizmos.DrawLine(
            slimeTradePoint.position, slimeExitPoint.position);
        Gizmos.DrawSphere(slimeTradePoint.position, 0.18f);
    }
#endif
}

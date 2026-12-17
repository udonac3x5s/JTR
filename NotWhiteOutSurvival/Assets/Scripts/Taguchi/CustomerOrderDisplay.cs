using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Common;

/// <summary>
/// 商人の注文を「アイコン画像 × 残り個数」で表示する。
/// OrderCanvas は商人Prefabの子、スクリプトは商人本体に付ける。
/// </summary>
public class CustomerOrderDisplay : MonoBehaviour
{
    [Serializable]
    public class OrderRowUI
    {
        public ItemType itemType = ItemType.Wood;
        public GameObject rowRoot;
        public Image iconImage;
        public TMP_Text countText;
    }

    [Header("参照")]
    [SerializeField] private CustomerMoveTest customer;
    [SerializeField] private Canvas orderCanvas;
    [SerializeField] private Camera targetCamera;

    [Header("画像＋個数表示")]
    [SerializeField] private List<OrderRowUI> rows = new List<OrderRowUI>();

    [Header("表示設定")]
    [Tooltip("ONなら未納品数、OFFなら要求時の個数を表示する")]
    [SerializeField] private bool showRemainingCount = true;
    [SerializeField, Min(0.05f)] private float refreshInterval = 0.1f;

    private float nextRefreshTime;

    private void Awake()
    {
        if (customer == null)
            customer = GetComponent<CustomerMoveTest>();
        if (targetCamera == null)
            targetCamera = Camera.main;
    }

    private void Start()
    {
        UpdateOrderDisplay();
    }

    private void Update()
    {
        if (Time.time < nextRefreshTime)
            return;

        nextRefreshTime = Time.time + refreshInterval;
        UpdateOrderDisplay();
    }

    private void LateUpdate()
    {
        if (orderCanvas == null)
            return;

        if (targetCamera == null)
            targetCamera = Camera.main;

        // NPCの向きに関係なく、以前と同じくカメラと平行にする。
        if (targetCamera != null)
            orderCanvas.transform.rotation = targetCamera.transform.rotation;
    }

    private void UpdateOrderDisplay()
    {
        if (customer == null || orderCanvas == null)
            return;

        var orders = customer.CurrentOrder;
        bool hasOrder = orders != null && orders.Count > 0 &&
                        !customer.hasReceivedItem;
        bool hasVisibleRow = false;

        foreach (OrderRowUI row in rows)
        {
            if (row == null || row.rowRoot == null)
                continue;

            int count = 0;
            if (hasOrder)
            {
                foreach (var order in orders)
                {
                    if (order == null || order.itemType != row.itemType)
                        continue;

                    count = showRemainingCount
                        ? order.RemainingCount
                        : order.requiredCount;
                    break;
                }
            }

            bool visible = hasOrder && count > 0;
            if (row.rowRoot.activeSelf != visible)
                row.rowRoot.SetActive(visible);

            if (!visible)
                continue;

            hasVisibleRow = true;
            if (row.countText != null)
            {
                string label = "×" + count;
                if (row.countText.text != label)
                    row.countText.text = label;
            }
            // iconImageはInspectorでSource Imageを設定して使用。
        }

        if (orderCanvas.gameObject.activeSelf != hasVisibleRow)
            orderCanvas.gameObject.SetActive(hasVisibleRow);
    }
}

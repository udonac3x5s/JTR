
using System.Text;
using UnityEngine;
using TMPro;

public class CustomerOrderDisplay : MonoBehaviour
{
    [Header("参照")]
    [SerializeField] private CustomerMoveTest customer;
    [SerializeField] private Canvas orderCanvas;
    [SerializeField] private TMP_Text orderText;
    [SerializeField] private Camera targetCamera;

    [Header("表示設定")]
    [Tooltip("ONなら未受取の個数を表示する")]
    [SerializeField] private bool showRemainingCount = true;

    [SerializeField, Min(0.05f)]
    private float refreshInterval = 0.1f;

    private float nextRefreshTime;
    private readonly StringBuilder builder = new StringBuilder();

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

        // NPCの向きに関係なくカメラに向ける
        if (targetCamera != null)
            orderCanvas.transform.rotation =
                targetCamera.transform.rotation;
    }

    private void UpdateOrderDisplay()
    {
        if (customer == null ||
            orderCanvas == null ||
            orderText == null)
            return;

        var orders = customer.CurrentOrder;

        // 注文がない、または受取完了なら非表示
        if (orders == null ||
            orders.Count == 0 ||
            customer.hasReceivedItem)
        {
            orderCanvas.gameObject.SetActive(false);
            return;
        }

        builder.Clear();

        foreach (var item in orders)
        {
            if (item == null)
                continue;

            int count = showRemainingCount
                ? item.RemainingCount
                : item.requiredCount;

            // 受取済みの種類は表示しない
            if (showRemainingCount && count <= 0)
                continue;

            if (builder.Length > 0)
                builder.Append('\n');

            string itemName;

            switch (item.itemType)
            {
                case Common.ItemType.Wood:
                    itemName = "Wood";
                    break;

                case Common.ItemType.Meat:
                    itemName = "Meet";
                    break;

                default:
                    itemName = item.itemType.ToString();
                    break;
            }

            builder.Append(itemName);
            builder.Append(" × ");
            builder.Append(count);
        }

        bool hasOrder = builder.Length > 0;

        if (orderCanvas.gameObject.activeSelf != hasOrder)
            orderCanvas.gameObject.SetActive(hasOrder);

        if (!hasOrder)
            return;

        string newText = builder.ToString();

        if (orderText.text != newText)
            orderText.text = newText;
    }
}

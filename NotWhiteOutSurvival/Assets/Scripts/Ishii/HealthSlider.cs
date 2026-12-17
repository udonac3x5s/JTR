
using UnityEngine;
using UnityEngine.UI;

public class HealthSlider : MonoBehaviour
{
    [Header("体力")]
    [SerializeField] private PlayerHealth targetHealth;
    [SerializeField] private Slider hpSlider;
    [SerializeField] private RectTransform hpCanvas;
    [SerializeField] private Camera targetCamera;

    private void Awake()
    {
        if (targetHealth == null)
            targetHealth = GetComponent<PlayerHealth>();

        if (targetCamera == null)
            targetCamera = Camera.main;
    }

    private void OnEnable()
    {
        UpdateHP();
    }

    private void Start()
    {
        UpdateHP();
    }

    private void OnDisable()
    {
        if (targetHealth != null)
        {
            HideHP();
        }
    }

    private void LateUpdate()
    {
        if (hpCanvas == null) return;

        if (targetCamera == null)
            targetCamera = Camera.main;

        // 回転をカメラに合わせる
        if (targetCamera != null)
            hpCanvas.rotation = targetCamera.transform.rotation;

        if (targetHealth.Hp <= 0)
            HideHP();
        else
            ShowHP();

        if (targetHealth.Hp == targetHealth.MaxHp)
            HideHP();

    }

    private void UpdateHP()
    {
        if (targetHealth == null || hpSlider == null)
            return;

        hpSlider.minValue = 0f;
        hpSlider.maxValue = 1f;

        hpSlider.value = (float)targetHealth.Hp / targetHealth.MaxHp;
    }

    private void HideHP()
    {
        UpdateHP();

        if (hpCanvas != null)
            hpCanvas.gameObject.SetActive(false);
    }

    private void ShowHP()
    {
        if (hpCanvas != null)
            hpCanvas.gameObject.SetActive(true);

        UpdateHP();
    }
}


using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using System.Collections.Generic;

public class PlayerMove : MonoBehaviour
{
    #region private変数
    [Header("設定")]
    [SerializeField] private float moveSpeed = 5f;      //プレイヤーの移動スピード
    [SerializeField] private float stickRadius = 60f;   //スティックが動ける範囲（半径）

    RectTransform stickRoot;                            //スティックの親（背景）
    RectTransform stickHandle;                          //スティックの子（動く丸）
    Animator animator;                                  //アニメーション用
    PlayerAction controls;                              //InputSystem用
    InputAction pressAction;                            //押した時
    InputAction positionAction;                         //タッチ位置アクション

    Vector2 moveInput;                                  //最終的な移動入力値
    Vector2 startTouchPos;                              //タッチを開始した座標
    Vector3 moveDirection;                              //3D空間での移動方向
    bool isUsingVirtual;                                //バーチャルパッド使用中フラグ
    #endregion

    #region Set関数
    /// <summary>
    /// 移動状態フラグセット処理
    /// </summary>
    /// <param name="move">移動状態</param>
    void SetIsRunning(bool move)
    {
        animator.SetBool("Running", move);
    }
    #endregion

    #region Unityイベント
    private void Awake()
    {
        //入力クラスのインスタンス化とAnimator取得
        controls = new PlayerAction();
        animator = GetComponent<Animator>();
    }

    void Start()
    {
        //初期化処理の呼び出し
        Init();

        //入力を有効にしてイベント登録
        controls.Player.Enable();
        pressAction = controls.Player.VirtualPress;
        positionAction = controls.Player.VirtualPosition;

        pressAction.started += OnStartTouch;
        pressAction.canceled += OnCanceledTouch;
    }

    void Update()
    {
        //バーチャルスティック操作中
        VirtualControl();

        //移動処理の呼び出し
        Move();
    }

    private void OnDisable()
    {
        if (controls == null) { return; }

        //イベント解除
        if (pressAction != null)
        {
            pressAction.started -= OnStartTouch;
            pressAction.canceled -= OnCanceledTouch;
        }

        controls.Player.Disable();
    }
    #endregion

    #region Start呼び出し関数
    /// <summary>
    /// スティックUIの取得と初期状態の設定
    /// </summary>
    void Init()
    {
        stickRoot = GameObject.Find("StickBack").GetComponent<RectTransform>();           //スティックの背景
        stickHandle = stickRoot.GetChild(0).gameObject.GetComponent<RectTransform>();     //スティック

        //初期状態ではスティックを隠す
        stickRoot.gameObject.SetActive(false);
    }
    #endregion

    #region Update呼び出し関数

    #region バーチャルパッド制御
    /// <summary>
    /// バーチャルスティックの入力値計算
    /// </summary>
    void VirtualControl()
    {
        //バーチャルスティック操作中
        if (isUsingVirtual)
        {
            Vector2 currentPos = positionAction.ReadValue<Vector2>();
            Vector2 diff = currentPos - startTouchPos;

            //スティックを半径内に制限して入力値(0～1)に変換
            Vector2 clampedDiff = Vector2.ClampMagnitude(diff, stickRadius);
            stickHandle.anchoredPosition = clampedDiff;

            moveInput = clampedDiff / stickRadius;
        }
    }
    #endregion

    #region 移動
    /// <summary>
    /// プレイヤー移動（全方向対応）
    /// </summary>
    void Move()
    {
        //バーチャルパッドを使っていない時のみ、キーボード入力を読み取る
        if (!isUsingVirtual)
        {
            moveInput = controls.Player.Move.ReadValue<Vector2>();
        }

        //入力が極端に小さい場合は止まる
        if (moveInput.magnitude < 0.1f)
        {
            moveDirection = Vector3.zero;
            SetIsRunning(false);
            return;
        }

        //2D入力(x,y)を3D空間の移動方向(x,z)に変換
        moveDirection = new Vector3(moveInput.x, 0, moveInput.y).normalized;

        //プレイヤーの向きを移動方向に合わせる
        transform.forward = moveDirection;

        //移動処理
        transform.position += moveDirection * moveSpeed * Time.deltaTime;

        //移動中フラグをセット
        SetIsRunning(true);
    }
    #endregion

    #region バーチャルパッド移動制御
    /// <summary>
    /// スティックの表示設定と位置固定
    /// </summary>
    void SetupJoystick(Vector2 target, bool status)
    {
        if (stickRoot == null) return;

        stickRoot.gameObject.SetActive(status);
        if (status)
        {
            //スクリーン座標を、UIのローカル座標に変換して代入
            RectTransform parentRect = stickRoot.parent as RectTransform;
            Canvas canvas = stickRoot.GetComponentInParent<Canvas>();
            Camera cam = (canvas.renderMode == RenderMode.ScreenSpaceOverlay) ? null : canvas.worldCamera;

            Vector2 localPos;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(parentRect, target, cam, out localPos);

            stickRoot.anchoredPosition = localPos;

            //Z軸を強制的に0にする
            stickRoot.transform.localPosition = new Vector3(stickRoot.transform.localPosition.x, stickRoot.transform.localPosition.y, 0f);

            //中身の位置をリセット
            stickHandle.anchoredPosition = Vector2.zero;
        }
    }

    /// <summary>
    /// 押し始めた時の処理
    /// </summary>
    void OnStartTouch(InputAction.CallbackContext context)
    {
        Vector2 touchPos = positionAction.ReadValue<Vector2>();

        //UI上なら無視する
        if (IsOverUI(touchPos))
        {
            Debug.Log("UIの上なので無視");
            return;
        }

        isUsingVirtual = true;
        startTouchPos = touchPos;
        SetupJoystick(touchPos, true);
    }

    /// <summary>
    /// 離された時の処理
    /// </summary>
    void OnCanceledTouch(InputAction.CallbackContext context)
    {
        isUsingVirtual = false;
        moveInput = Vector2.zero;
        SetupJoystick(Vector2.zero, false); //パッドを非表示
        SetIsRunning(false);
    }

    /// <summary>
    /// マウスやタップがUI要素の上にあるか判定
    /// </summary>
    private bool IsOverUI(Vector2 pos)
    {
        if (EventSystem.current == null) return false;
        PointerEventData eventData = new PointerEventData(EventSystem.current) { position = pos };
        List<RaycastResult> results = new List<RaycastResult>();
        EventSystem.current.RaycastAll(eventData, results);

        foreach (var hit in results)
        {
            //ButtonなどのSelectableコンポーネントがあればUIとみなす
            if (hit.gameObject.GetComponent<Selectable>() != null) return true;
        }
        return false;
    }
    #endregion

    #endregion
}
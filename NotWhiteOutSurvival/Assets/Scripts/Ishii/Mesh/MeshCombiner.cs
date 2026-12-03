using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 「Mesh」オブジェクトに付ける。子オブジェクトの MeshFilter を1つの Mesh に結合する。
/// マテリアルが複数ある場合は、マテリアルごとのサブメッシュにまとめる。
/// </summary>
[RequireComponent(typeof(MeshFilter))]
[RequireComponent(typeof(MeshRenderer))]
public class MeshCombiner : MonoBehaviour
{
    [Header("実行タイミング")]
    [Tooltip("ONなら、ゲーム開始時(Start)に自動で結合する")]
    [SerializeField] private bool combineOnStart = true;

    [Header("結合後")]
    [Tooltip("ONなら、結合した子の見た目(MeshRenderer)を非表示にする。当たり判定やスクリプトは残る")]
    [SerializeField] private bool hideChildRenderers = true;

    private readonly List<Renderer> hiddenRenderers = new List<Renderer>();
    private Mesh combinedMesh;

    public bool IsCombined => combinedMesh != null;

    private void Start()
    {
        if (combineOnStart) Combine();
    }

    [ContextMenu("Combine")]
    public void Combine()
    {
        if (IsCombined) return;

        // マテリアルごとに、結合する Mesh をまとめる
        var groups = new Dictionary<Material, List<CombineInstance>>();
        var order = new List<Material>(); // マテリアルの並びを固定する

        Matrix4x4 toLocal = transform.worldToLocalMatrix;
        var filters = GetComponentsInChildren<MeshFilter>(false);

        foreach (var mf in filters)
        {
            if (mf.transform == transform) continue;          // 自分自身(結合先)は除く
            var mr = mf.GetComponent<MeshRenderer>();
            if (mr == null || !mr.enabled || mf.sharedMesh == null) continue;

            Mesh mesh = mf.sharedMesh;
            Material[] mats = mr.sharedMaterials;

            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                Material mat = mats.Length > 0 ? mats[Mathf.Min(sub, mats.Length - 1)] : null;
                if (mat == null) continue;

                if (!groups.TryGetValue(mat, out var list))
                {
                    list = new List<CombineInstance>();
                    groups[mat] = list;
                    order.Add(mat);
                }

                list.Add(new CombineInstance
                {
                    mesh = mesh,
                    subMeshIndex = sub,
                    transform = toLocal * mf.transform.localToWorldMatrix
                });
            }

            hiddenRenderers.Add(mr);
        }

        if (order.Count == 0)
        {
            Debug.LogWarning("MeshCombiner: 結合できる子の Mesh がありません。", this);
            return;
        }

        // マテリアルごとに1つの Mesh にしてから、サブメッシュとして1つにまとめる
        var perMaterial = new CombineInstance[order.Count];
        for (int i = 0; i < order.Count; i++)
        {
            var m = new Mesh { indexFormat = IndexFormat.UInt32 };
            m.CombineMeshes(groups[order[i]].ToArray(), true, true);
            perMaterial[i] = new CombineInstance { mesh = m, subMeshIndex = 0, transform = Matrix4x4.identity };
        }

        combinedMesh = new Mesh { name = "CombinedMesh", indexFormat = IndexFormat.UInt32 };
        combinedMesh.CombineMeshes(perMaterial, false, false);

        // 一時的に作った Mesh は不要
        foreach (var ci in perMaterial) Destroy(ci.mesh);

        GetComponent<MeshFilter>().sharedMesh = combinedMesh;
        GetComponent<MeshRenderer>().sharedMaterials = order.ToArray();

        if (hideChildRenderers)
            foreach (var r in hiddenRenderers) r.enabled = false;
        else
            hiddenRenderers.Clear();
    }

    /// <summary>結合を解除して、子の見た目を元に戻す</summary>
    [ContextMenu("Uncombine")]
    public void Uncombine()
    {
        if (!IsCombined) return;

        foreach (var r in hiddenRenderers) if (r != null) r.enabled = true;
        hiddenRenderers.Clear();

        GetComponent<MeshFilter>().sharedMesh = null;
        Destroy(combinedMesh);
        combinedMesh = null;
    }

    private void OnDestroy()
    {
        if (combinedMesh != null) Destroy(combinedMesh);
    }
}
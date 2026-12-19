#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CyanStars.Framework;
using UnityEngine;
using GameObjectPoolManager = CyanStars.Framework.GameObjectPool.GameObjectPoolManager;

namespace CyanStars.Utils.ScrollRectEx
{
    /// <summary>
    /// 虚拟纵向滚动列表
    /// </summary>
    /// <remarks>
    /// 这个列表分为两个模块：
    /// - 窗口化：将所有 items 扁平记录，使用一个线段树快速计算所有 items 的位置，对比正在展示的 items 计算需要展示的 items 形成 diff，对物体池做操作
    /// - 层级化：通过上一步计算出需要 diff 后，对本次创建的 items 调整层级关系，通过 Unity 层级机制自然渲染
    /// </remarks>
    public class VirtualScrollRect : ControllableScrollRect
    {
        [SerializeField]
        private ContentDirection contentDirection;

        [SerializeField]
        private float overscan;


        private readonly List<VirtualScrollItem> Items = new(); // 所有的物体数据，按纵向起点升序排列
        private readonly Dictionary<VirtualScrollItem, GameObject> VisibleItems = new(); // 正在显示的物体及其实例
        private readonly Dictionary<VirtualScrollItem, CancellationTokenSource> LoadingItems = new(); // 正在异步加载的物体及其取消令牌
        private readonly Dictionary<string, RectTransform> LayerNameToRectTransform = new();
        private readonly Dictionary<GameObject, (float BottomOffset, float TopOffset)> PrefabVerticalOffsets = new();

        private readonly HashSet<VirtualScrollItem> NewVisibleItems = new();
        private readonly List<VirtualScrollItem> RecycledItems = new();
        private readonly List<VirtualScrollItem> CanceledLoads = new();
        private readonly List<Task> LoadTasks = new();

        private static GameObjectPoolManager Pool => GameRoot.GameObjectPool;
        private float[] segmentTreeMaxEnd = Array.Empty<float>(); // 线段树节点记录的子树最大纵向终点


        protected override void Awake()
        {
            base.Awake();

            if (base.content == null)
                throw new NullReferenceException("content is null");

            float pivotY = contentDirection == ContentDirection.TopToBottom ? 1f : 0f;
            base.content.pivot = new Vector2(base.content.pivot.x, pivotY);
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            onValueChanged.AddListener(RefreshItemsInternal);
        }

        protected override void OnDisable()
        {
            onValueChanged.RemoveListener(RefreshItemsInternal);
            CancelAllLoading();
            base.OnDisable();
        }

        protected override void OnDestroy()
        {
            CancelAllLoading();
            foreach (var pair in VisibleItems)
                Pool.ReleaseGameObject(pair.Key.Prefab, pair.Value);
            VisibleItems.Clear();
            base.OnDestroy();
        }


        /// <summary>
        /// 按顺序预创建并排列层级
        /// </summary>
        public void RegisterLayers(IEnumerable<string> layerNames)
        {
            foreach (string layerName in layerNames)
            {
                RectTransform layer = GetOrCreateLayerTransform(layerName);
                if (layer != base.content)
                    layer.SetAsLastSibling();
            }
        }

        /// <summary>
        /// 批量添加物体
        /// </summary>
        public void AddItems(IEnumerable<VirtualScrollItem> items)
        {
            Items.AddRange(items);
            RebuildSegmentTree();
            _ = RefreshItemsAsync();
        }

        /// <summary>
        /// 添加单个物体
        /// </summary>
        /// <param name="prefab">预制体</param>
        /// <param name="position">物体相对于 content 轴心的位置</param>
        /// <param name="ownerLayerName">层级名</param>
        /// <remarks>此操作会立刻刷新线段树和 UI 并造成开销，如需批量添加请改用性能优化的 <see cref="AddItems" /></remarks>
        public void AddItem(GameObject prefab, Vector2 position, string ownerLayerName)
        {
            Items.Add(new VirtualScrollItem(prefab, position, ownerLayerName));
            RebuildSegmentTree();
            _ = RefreshItemsAsync();
        }


        private void RefreshItemsInternal(Vector2 vector2) => _ = RefreshItemsAsync();

        /// <summary>
        /// 刷新所有元素
        /// </summary>
        public async Task RefreshItemsAsync()
        {
            if (base.content == null || base.viewRect == null)
                throw new NullReferenceException("content or viewRect is null");

            (float windowMinY, float windowMaxY) = GetVisibleWindow();

            QueryVisibleItems(windowMinY, windowMaxY, NewVisibleItems);

            // 放回所有在 VisibleItems 中且不在 newVisibleItems 中的物体
            RecycledItems.Clear();
            foreach (var pair in VisibleItems)
            {
                if (!NewVisibleItems.Contains(pair.Key))
                    RecycledItems.Add(pair.Key);
            }

            foreach (var item in RecycledItems)
            {
                if (VisibleItems.Remove(item, out GameObject? go))
                    Pool.ReleaseGameObject(item.Prefab, go);
            }

            // 仅取消已滑出窗口的加载任务，保留仍在窗口内的任务
            CanceledLoads.Clear();
            foreach (var pair in LoadingItems)
            {
                if (!NewVisibleItems.Contains(pair.Key))
                    CanceledLoads.Add(pair.Key);
            }

            foreach (var item in CanceledLoads)
            {
                if (LoadingItems.Remove(item, out CancellationTokenSource? itemCts))
                    itemCts.Cancel();
            }

            // 取出不在 VisibleItems 且在 newVisibleItems 中的物体，并调整父层级
            LoadTasks.Clear();
            foreach (var item in NewVisibleItems)
            {
                if (VisibleItems.ContainsKey(item) || LoadingItems.ContainsKey(item))
                    continue;

                RectTransform parent = GetOrCreateLayerTransform(item.OwnerLayerName);
                var itemCts = new CancellationTokenSource();
                LoadingItems.Add(item, itemCts);
                LoadTasks.Add(LoadItemAsync(item, parent, itemCts));
            }

            if (LoadTasks.Count > 0)
                await Task.WhenAll(LoadTasks);
        }

        private async Task LoadItemAsync(VirtualScrollItem item, RectTransform parent, CancellationTokenSource itemCts)
        {
            CancellationToken token = itemCts.Token;
            GameObject? go;
            try
            {
                go = await Pool.GetGameObjectAsync(item.Prefab, parent, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            finally
            {
                if (LoadingItems.TryGetValue(item, out CancellationTokenSource? current) && ReferenceEquals(current, itemCts))
                    LoadingItems.Remove(item);
                itemCts.Dispose();
            }

            if (go == null)
                return;

            if (token.IsCancellationRequested || this == null || !isActiveAndEnabled)
            {
                Pool.ReleaseGameObject(item.Prefab, go);
                return;
            }

            if (go.transform.parent != parent)
                go.transform.SetParent(parent, false);
            SetItemPosition(item, go);
            go.SetActive(true);
            VisibleItems.Add(item, go);
        }

        private void CancelAllLoading()
        {
            foreach (var itemCts in LoadingItems.Values)
                itemCts.Cancel();
            LoadingItems.Clear();
        }

        private static void SetItemPosition(in VirtualScrollItem item, GameObject go)
        {
            go.transform.localPosition = new Vector3(item.Position.x, item.Position.y, 0f);
        }

        private RectTransform GetOrCreateLayerTransform(string layerName)
        {
            if (LayerNameToRectTransform.TryGetValue(layerName, out RectTransform? rectTransform))
                return rectTransform;

            VirtualScrollItem.ValidateLayerName(layerName);

            RectTransform newRectTransform;
            if (layerName == "")
            {
                newRectTransform = base.content;
            }
            else
            {
                var go = new GameObject(layerName, typeof(RectTransform));
                newRectTransform = (RectTransform)go.transform;
                newRectTransform.SetParent(base.content, false);
                newRectTransform.pivot = base.content.pivot;
                newRectTransform.anchorMin = Vector2.zero;
                newRectTransform.anchorMax = Vector2.one;
                newRectTransform.offsetMin = Vector2.zero;
                newRectTransform.offsetMax = Vector2.zero;
                go.layer = base.content.gameObject.layer;
            }
            LayerNameToRectTransform[layerName] = newRectTransform;
            return newRectTransform;
        }

        private void RebuildSegmentTree()
        {
            Items.Sort((a, b) => GetItemMinY(a).CompareTo(GetItemMinY(b)));

            if (Items.Count == 0)
            {
                segmentTreeMaxEnd = Array.Empty<float>();
                return;
            }

            int leafCount = Mathf.NextPowerOfTwo(Items.Count);
            segmentTreeMaxEnd = new float[leafCount * 2];
            Array.Fill(segmentTreeMaxEnd, float.NegativeInfinity);

            for (int i = 0; i < Items.Count; i++)
                segmentTreeMaxEnd[leafCount + i] = GetItemMaxY(Items[i]);

            for (int node = leafCount - 1; node >= 1; node--)
                segmentTreeMaxEnd[node] = Mathf.Max(segmentTreeMaxEnd[node * 2], segmentTreeMaxEnd[node * 2 + 1]);
        }

        private (float MinY, float MaxY) GetVisibleWindow()
        {
            // TODO: 若 viewRect 与 content 之间存在旋转，需转换四个角点计算包围盒
            Rect viewportRect = base.viewRect.rect;
            Vector3 cornerA = base.content.InverseTransformPoint(base.viewRect.TransformPoint(new Vector3(viewportRect.xMin, viewportRect.yMin)));
            Vector3 cornerB = base.content.InverseTransformPoint(base.viewRect.TransformPoint(new Vector3(viewportRect.xMax, viewportRect.yMax)));
            return (Mathf.Min(cornerA.y, cornerB.y) - overscan, Mathf.Max(cornerA.y, cornerB.y) + overscan);
        }

        private void QueryVisibleItems(float windowMinY, float windowMaxY, HashSet<VirtualScrollItem> results)
        {
            results.Clear();
            if (Items.Count == 0 || windowMinY > windowMaxY)
                return;

            int low = 0;
            int high = Items.Count;
            while (low < high)
            {
                int mid = (low + high) / 2;
                if (GetItemMinY(Items[mid]) <= windowMaxY)
                    low = mid + 1;
                else
                    high = mid;
            }

            int maxIndex = low;
            if (maxIndex == 0)
                return;

            CollectVisibleItems(1, 0, segmentTreeMaxEnd.Length / 2, maxIndex, windowMinY, results);
        }

        private void CollectVisibleItems(
            int node,
            int left,
            int right,
            int maxIndex,
            float windowMinY,
            HashSet<VirtualScrollItem> results
        )
        {
            if (left >= maxIndex || segmentTreeMaxEnd[node] < windowMinY)
                return;

            if (right - left == 1)
            {
                results.Add(Items[left]);
                return;
            }

            int mid = (left + right) / 2;
            CollectVisibleItems(node * 2, left, mid, maxIndex, windowMinY, results);
            CollectVisibleItems(node * 2 + 1, mid, right, maxIndex, windowMinY, results);
        }

        private (float BottomOffset, float TopOffset) GetPrefabVerticalOffsets(GameObject prefab)
        {
            if (PrefabVerticalOffsets.TryGetValue(prefab, out var offsets))
                return offsets;

            if (!prefab.TryGetComponent(out RectTransform rectTransform))
                throw new MissingComponentException($"Prefab '{prefab.name}' must have a RectTransform component.");

            float height = rectTransform.rect.height;
            float pivotY = rectTransform.pivot.y;
            offsets = (-height * pivotY, height * (1f - pivotY));
            PrefabVerticalOffsets.Add(prefab, offsets);
            return offsets;
        }

        private float GetItemMinY(in VirtualScrollItem item) => item.Position.y + GetPrefabVerticalOffsets(item.Prefab).BottomOffset;

        private float GetItemMaxY(in VirtualScrollItem item) => item.Position.y + GetPrefabVerticalOffsets(item.Prefab).TopOffset;
    }
}

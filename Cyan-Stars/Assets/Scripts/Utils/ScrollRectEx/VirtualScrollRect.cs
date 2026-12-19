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
    /// 列表分为两个模块：
    /// - 窗口化：将所有 items 扁平记录，通过线段树查询可见窗口内的 items，对比当前显示集合计算 diff 并操作对象池。
    /// - 层级化：对新创建的 items 调整父层级，利用 Unity 层级机制自然渲染。
    /// </remarks>
    public class VirtualScrollRect : ControllableScrollRect
    {
        [SerializeField]
        private ContentDirection contentDirection;

        [SerializeField]
        private float overscan;

        // --- 运行时数据 ---

        private readonly List<VirtualScrollItem> items = new(); // 按纵向起点升序排列
        private readonly Dictionary<VirtualScrollItem, GameObject> visibleItems = new();
        private readonly Dictionary<VirtualScrollItem, CancellationTokenSource> loadingItems = new();
        private readonly Dictionary<string, RectTransform> layerNameToRectTransform = new();
        private readonly Dictionary<GameObject, (float BottomOffset, float TopOffset)> prefabVerticalOffsets = new();

        private float[] segmentTreeMaxEnd = Array.Empty<float>(); // 节点记录子树的最大纵向终点

        // --- 复用容器 ---

        private readonly HashSet<VirtualScrollItem> newVisibleItems = new();
        private readonly List<VirtualScrollItem> recycledItems = new();
        private readonly List<VirtualScrollItem> canceledLoads = new();
        private readonly List<Task> loadTasks = new();

        private static GameObjectPoolManager Pool => GameRoot.GameObjectPool;

        // --- Unity 生命周期 ---

        protected override void Awake()
        {
            base.Awake();

            if (content == null)
                throw new NullReferenceException("content is null");

            float pivotY = contentDirection == ContentDirection.TopToBottom ? 1f : 0f;
            content.pivot = new Vector2(content.pivot.x, pivotY);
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
            foreach (var pair in visibleItems)
                Pool.ReleaseGameObject(pair.Key.Prefab, pair.Value);
            visibleItems.Clear();
            base.OnDestroy();
        }

        // --- 公开 API ---

        /// <summary>
        /// 按顺序预创建并排列层级
        /// </summary>
        public void RegisterLayers(IEnumerable<string> layerNames)
        {
            foreach (string layerName in layerNames)
            {
                RectTransform layer = GetOrCreateLayerTransform(layerName);
                if (layer != content)
                    layer.SetAsLastSibling();
            }
        }

        /// <summary>
        /// 批量添加物体
        /// </summary>
        public void AddItems(IEnumerable<VirtualScrollItem> newItems)
        {
            items.AddRange(newItems);
            OnItemsChanged();
        }

        /// <summary>
        /// 添加单个物体
        /// </summary>
        /// <param name="prefab">预制体</param>
        /// <param name="position">物体相对于 content 轴心的位置</param>
        /// <param name="ownerLayerName">层级名</param>
        /// <remarks>此操作会立刻刷新线段树和 UI，批量添加请使用 <see cref="AddItems"/></remarks>
        public void AddItem(GameObject prefab, Vector2 position, string ownerLayerName)
        {
            items.Add(new VirtualScrollItem(prefab, position, ownerLayerName));
            OnItemsChanged();
        }

        /// <summary>
        /// 刷新可见窗口内的所有元素
        /// </summary>
        public async Task RefreshItemsAsync()
        {
            if (content == null || viewRect == null)
                throw new NullReferenceException("content or viewRect is null");

            (float windowMinY, float windowMaxY) = GetVisibleWindow();
            QueryVisibleItems(windowMinY, windowMaxY, newVisibleItems);

            RecycleOutOfWindowItems();
            CancelOutOfWindowLoads();
            LoadEnteringItems();

            if (loadTasks.Count > 0)
                await Task.WhenAll(loadTasks);
        }

        // --- 窗口刷新与异步加载 ---

        private void RefreshItemsInternal(Vector2 vector2) => _ = RefreshItemsAsync();

        private void OnItemsChanged()
        {
            RebuildSegmentTree();
            _ = RefreshItemsAsync();
        }

        private void RecycleOutOfWindowItems()
        {
            recycledItems.Clear();
            foreach (var pair in visibleItems)
            {
                if (!newVisibleItems.Contains(pair.Key))
                    recycledItems.Add(pair.Key);
            }

            foreach (var item in recycledItems)
            {
                if (visibleItems.Remove(item, out GameObject? go))
                    Pool.ReleaseGameObject(item.Prefab, go);
            }
        }

        private void CancelOutOfWindowLoads()
        {
            canceledLoads.Clear();
            foreach (var pair in loadingItems)
            {
                if (!newVisibleItems.Contains(pair.Key))
                    canceledLoads.Add(pair.Key);
            }

            foreach (var item in canceledLoads)
            {
                if (loadingItems.Remove(item, out CancellationTokenSource? itemCts))
                    itemCts.Cancel();
            }
        }

        private void LoadEnteringItems()
        {
            loadTasks.Clear();
            foreach (var item in newVisibleItems)
            {
                if (visibleItems.ContainsKey(item) || loadingItems.ContainsKey(item))
                    continue;

                RectTransform parent = GetOrCreateLayerTransform(item.OwnerLayerName);
                var itemCts = new CancellationTokenSource();
                loadingItems.Add(item, itemCts);
                loadTasks.Add(LoadItemAsync(item, parent, itemCts));
            }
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
                if (loadingItems.TryGetValue(item, out CancellationTokenSource? current) && ReferenceEquals(current, itemCts))
                    loadingItems.Remove(item);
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
            visibleItems.Add(item, go);
        }

        private void CancelAllLoading()
        {
            foreach (var itemCts in loadingItems.Values)
                itemCts.Cancel();
            loadingItems.Clear();
        }

        // --- 层级与位置 ---

        private RectTransform GetOrCreateLayerTransform(string layerName)
        {
            if (layerNameToRectTransform.TryGetValue(layerName, out RectTransform? rectTransform))
                return rectTransform;

            VirtualScrollItem.ValidateLayerName(layerName);

            RectTransform layerTransform;
            if (layerName == "")
            {
                layerTransform = content;
            }
            else
            {
                var go = new GameObject(layerName, typeof(RectTransform));
                layerTransform = (RectTransform)go.transform;
                layerTransform.SetParent(content, false);
                layerTransform.pivot = content.pivot;
                layerTransform.anchorMin = Vector2.zero;
                layerTransform.anchorMax = Vector2.one;
                layerTransform.offsetMin = Vector2.zero;
                layerTransform.offsetMax = Vector2.zero;
                go.layer = content.gameObject.layer;
            }

            layerNameToRectTransform[layerName] = layerTransform;
            return layerTransform;
        }

        private static void SetItemPosition(in VirtualScrollItem item, GameObject go)
        {
            go.transform.localPosition = new Vector3(item.Position.x, item.Position.y, 0f);
        }

        // --- 线段树与范围查询 ---

        private void RebuildSegmentTree()
        {
            items.Sort((a, b) => GetItemMinY(a).CompareTo(GetItemMinY(b)));

            if (items.Count == 0)
            {
                segmentTreeMaxEnd = Array.Empty<float>();
                return;
            }

            int leafCount = Mathf.NextPowerOfTwo(items.Count);
            segmentTreeMaxEnd = new float[leafCount * 2];
            Array.Fill(segmentTreeMaxEnd, float.NegativeInfinity);

            for (int i = 0; i < items.Count; i++)
                segmentTreeMaxEnd[leafCount + i] = GetItemMaxY(items[i]);

            for (int node = leafCount - 1; node >= 1; node--)
                segmentTreeMaxEnd[node] = Mathf.Max(segmentTreeMaxEnd[node * 2], segmentTreeMaxEnd[node * 2 + 1]);
        }

        private (float MinY, float MaxY) GetVisibleWindow()
        {
            // TODO: 若 viewRect 与 content 之间存在旋转，需转换四个角点计算包围盒
            Rect viewportRect = viewRect.rect;
            Vector3 cornerA = content.InverseTransformPoint(viewRect.TransformPoint(new Vector3(viewportRect.xMin, viewportRect.yMin)));
            Vector3 cornerB = content.InverseTransformPoint(viewRect.TransformPoint(new Vector3(viewportRect.xMax, viewportRect.yMax)));
            return (Mathf.Min(cornerA.y, cornerB.y) - overscan, Mathf.Max(cornerA.y, cornerB.y) + overscan);
        }

        private void QueryVisibleItems(float windowMinY, float windowMaxY, HashSet<VirtualScrollItem> results)
        {
            results.Clear();
            if (items.Count == 0 || windowMinY > windowMaxY)
                return;

            int maxIndex = FindUpperBoundByMinY(windowMaxY);
            if (maxIndex == 0)
                return;

            CollectVisibleItems(1, 0, segmentTreeMaxEnd.Length / 2, maxIndex, windowMinY, results);
        }

        private int FindUpperBoundByMinY(float windowMaxY)
        {
            int low = 0;
            int high = items.Count;
            while (low < high)
            {
                int mid = (low + high) / 2;
                if (GetItemMinY(items[mid]) <= windowMaxY)
                    low = mid + 1;
                else
                    high = mid;
            }
            return low;
        }

        private void CollectVisibleItems(
            int node,
            int left,
            int right,
            int maxIndex,
            float windowMinY,
            HashSet<VirtualScrollItem> results)
        {
            if (left >= maxIndex || segmentTreeMaxEnd[node] < windowMinY)
                return;

            if (right - left == 1)
            {
                results.Add(items[left]);
                return;
            }

            int mid = (left + right) / 2;
            CollectVisibleItems(node * 2, left, mid, maxIndex, windowMinY, results);
            CollectVisibleItems(node * 2 + 1, mid, right, maxIndex, windowMinY, results);
        }

        private (float BottomOffset, float TopOffset) GetPrefabVerticalOffsets(GameObject prefab)
        {
            if (prefabVerticalOffsets.TryGetValue(prefab, out var offsets))
                return offsets;

            if (!prefab.TryGetComponent(out RectTransform rectTransform))
                throw new MissingComponentException($"Prefab '{prefab.name}' must have a RectTransform component.");

            float height = rectTransform.rect.height;
            float pivotY = rectTransform.pivot.y;
            offsets = (-height * pivotY, height * (1f - pivotY));
            prefabVerticalOffsets.Add(prefab, offsets);
            return offsets;
        }

        private float GetItemMinY(in VirtualScrollItem item) => item.Position.y + GetPrefabVerticalOffsets(item.Prefab).BottomOffset;

        private float GetItemMaxY(in VirtualScrollItem item) => item.Position.y + GetPrefabVerticalOffsets(item.Prefab).TopOffset;
    }
}

#nullable enable

using System;
using CyanStars.Chart;
using CyanStars.Framework;
using CyanStars.Gameplay.ChartEditor;
using CyanStars.Gameplay.ChartEditor.Procedure;
using CyanStars.Gameplay.MusicGame;
using CyanStars.Utils.ScrollRectEx;
using CyanStars.Utils.SelectableUI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CyanStars
{
    [RequireComponent(typeof(Canvas))]
    [RequireComponent(typeof(PopupEffectController))]
    public class ChartPackSelectionPopup : MonoBehaviour, LoopScrollDataSource
    {
        [SerializeField]
        private Button closePopupButton = null!;

        [SerializeField]
        private Button createChartPackButton = null!;

        [SerializeField]
        private Button importChartPackButton = null!;

        [SerializeField]
        private Button openChartPackFolderButton = null!;

        [SerializeField]
        private TMP_Text chartPackPathText = null!;


        [SerializeField]
        private LoopVerticalScrollRect chartPackScrollRect = null!;

        [SerializeField]
        private LoopScrollGameObjectPoolSource chartPackPrefabSource = null!;

        [SerializeField]
        private LoopVerticalScrollRect chartScrollRect = null!;

        [SerializeField]
        private LoopScrollGameObjectPoolSource chartPrefabSource = null!;


        [SerializeField]
        private Button copyChartPackButton = null!;

        [SerializeField]
        private SelectableStateObserver copyChartPackStateObserver = null!;

        [SerializeField]
        private Button moveUpChartPackButton = null!;

        [SerializeField]
        private SelectableStateObserver moveUpChartPackStateObserver = null!;

        [SerializeField]
        private Button moveDownChartPackButton = null!;

        [SerializeField]
        private SelectableStateObserver moveDownChartPackStateObserver = null!;

        [SerializeField]
        private Button deleteChartPackButton = null!;

        [SerializeField]
        private SelectableStateObserver deleteChartPackStateObserver = null!;


        [SerializeField]
        private Button createChartButton = null!;

        [SerializeField]
        private Button copyChartButton = null!;

        [SerializeField]
        private Button moveUpChartButton = null!;

        [SerializeField]
        private Button moveDownChartButton = null!;

        [SerializeField]
        private Button deleteButton = null!;

        [SerializeField]
        private Button enterChartEditorButton = null!;

        private Canvas canvas = null!;
        private PopupEffectController popupEffectController = null!;
        private ChartModule chartModule = null!;
        private RuntimeChartPack? displayedChartPack;

        /// <summary>
        /// 弹窗关闭完成时触发
        /// </summary>
        public event Action? OnClosed;


        /// <summary>
        /// 由选曲面板注入运行时依赖
        /// </summary>
        public void Init(ChartModule chartModule)
        {
            this.chartModule = chartModule;

            canvas = GetComponent<Canvas>();
            popupEffectController = GetComponent<PopupEffectController>();

            canvas.enabled = false;
            chartPackScrollRect.prefabSource = chartPackPrefabSource;
            chartPackScrollRect.dataSource = this;
            chartScrollRect.prefabSource = chartPrefabSource;
            chartScrollRect.dataSource = new ChartListItemDataSource(this);

            chartPackPathText.text = $"社区谱包目录\n{ChartModule.PlayerChartPacksRootPath}";
            chartModule.OnChartDataChanged += OnChartDataChanged;
        }

        private void OnDestroy()
        {
            if (chartModule != null)
                chartModule.OnChartDataChanged -= OnChartDataChanged;
        }

        private void OnEnable()
        {
            closePopupButton.onClick.AddListener(CloseCanvas);

            createChartPackButton.onClick.AddListener(OnCreateChartPackButtonClicked);
            importChartPackButton.onClick.AddListener(OnImportChartPackButtonClicked);
            openChartPackFolderButton.onClick.AddListener(OnOpenChartPackFolderButtonClicked);
            copyChartPackButton.onClick.AddListener(OnCopyChartPackButtonClicked);
            moveUpChartPackButton.onClick.AddListener(OnMoveUpChartPackButtonClicked);
            moveDownChartPackButton.onClick.AddListener(OnMoveDownChartPackButtonClicked);
            deleteChartPackButton.onClick.AddListener(OnDeleteChartPackButtonClicked);
            createChartButton.onClick.AddListener(OnCreateChartButtonClicked);
        }

        private void OnDisable()
        {
            closePopupButton.onClick.RemoveListener(CloseCanvas);

            createChartPackButton.onClick.RemoveListener(OnCreateChartPackButtonClicked);
            importChartPackButton.onClick.RemoveListener(OnImportChartPackButtonClicked);
            openChartPackFolderButton.onClick.RemoveListener(OnOpenChartPackFolderButtonClicked);
            copyChartPackButton.onClick.RemoveListener(OnCopyChartPackButtonClicked);
            moveUpChartPackButton.onClick.RemoveListener(OnMoveUpChartPackButtonClicked);
            moveDownChartPackButton.onClick.RemoveListener(OnMoveDownChartPackButtonClicked);
            deleteChartPackButton.onClick.RemoveListener(OnDeleteChartPackButtonClicked);
            createChartButton.onClick.RemoveListener(OnCreateChartButtonClicked);
        }


        /// <summary>
        /// 关闭弹窗并重置弹窗与列表状态
        /// </summary>
        public void ResetState()
        {
            canvas.enabled = false;
            popupEffectController.ResetState();
            chartPackScrollRect.ClearCells();
            chartScrollRect.ClearCells();
        }

        public async void OpenCanvas()
        {
            if (canvas.enabled)
                return;

            canvas.enabled = true;
            RefreshChartPackList();
            RefreshChartList(refill: true);
            try
            {
                await popupEffectController.ShowPopupCanvas();
            }
            catch (OperationCanceledException)
            {
                // 被后续操作或重置取消
            }
        }

        private async void CloseCanvas()
        {
            try
            {
                await popupEffectController.HidePopupCanvas();
            }
            catch (OperationCanceledException)
            {
                // 被后续操作或重置取消，不再触发关闭完成回调
                return;
            }

            canvas.enabled = false;
            OnClosed?.Invoke();
        }

        public void ProvideData(Transform itemTransform, int itemIndex)
        {
            ChartPackListItem item = itemTransform.GetComponent<ChartPackListItem>();
            if (item == null)
                throw new MissingComponentException($"谱包列表项缺少 {nameof(ChartPackListItem)} 组件");

            RuntimeChartPack chartPack = chartModule.RuntimeChartPacks[itemIndex];
            item.Bind(
                itemIndex,
                title: chartPack.ChartPackData.Title,
                showInternalBadge: chartPack.IsInternal,
                isSelected: chartModule.SelectedChartPackIndex == itemIndex,
                onSelected: OnChartPackListItemSelected
            );
        }

        private void ProvideChartListItemData(Transform itemTransform, int itemIndex)
        {
            ChartListItem item = itemTransform.GetComponent<ChartListItem>();
            if (item == null)
                throw new MissingComponentException($"谱面列表项缺少 {nameof(ChartListItem)} 组件");

            ChartMetaData chartMetaData = chartModule.SelectedRuntimeChartPack.ChartPackData.ChartMetaDatas[itemIndex];
            item.Bind(
                itemIndex,
                chartMetaData,
                isSelected: chartModule.SelectedChartIndex == itemIndex,
                onSelected: OnChartListItemSelected
            );
        }

        private void UpdateChartPackActionButtonStates()
        {
            int selectedChartPackIndex = chartModule.SelectedChartPackIndex;
            copyChartPackStateObserver.SetInteractable(true);
            moveUpChartPackStateObserver.SetInteractable(chartModule.CanMoveUp(selectedChartPackIndex));
            moveDownChartPackStateObserver.SetInteractable(chartModule.CanMoveDown(selectedChartPackIndex));
            deleteChartPackStateObserver.SetInteractable(chartModule.CanDeleteChartPack(selectedChartPackIndex));
        }

        private void OnChartPackListItemSelected(int itemIndex)
        {
            chartModule.SelectChartPack(itemIndex);
        }

        private void OnChartListItemSelected(int itemIndex)
        {
            chartModule.PreSelectChart(itemIndex);
        }

        private void OnCreateChartPackButtonClicked()
        {
            if (chartModule.CreateNewChartPack() == null)
                return;

            GameRoot.ChangeProcedure<ChartEditorProcedure>();
        }

        private async void OnCreateChartButtonClicked()
        {
            if (!chartModule.CreateNewChart(chartModule.SelectedChartPackIndex))
                return;

            await chartModule.LoadSelectedChartDataAsync();
            if (chartModule.ChartData == null)
                return;

            GameRoot.ChangeProcedure<ChartEditorProcedure>();
        }

        private void OnImportChartPackButtonClicked()
        {
            if (!GameRoot.File.Environment.CanImportExternalFolder)
            {
                Debug.LogWarning("当前平台暂不支持导入外部谱包");
                return;
            }

            GameRoot.File.TryOpenLoadFolderPathBrowser(OnImportFolderSelected, null, "选择谱包文件夹");
        }

        private async void OnImportFolderSelected(string sourceFolderPath)
        {
            await chartModule.ImportChartPackAsync(sourceFolderPath);
        }

        private static void OnOpenChartPackFolderButtonClicked()
        {
            Application.OpenURL(new Uri(ChartModule.PlayerChartPacksRootPath).AbsoluteUri);
        }

        private async void OnCopyChartPackButtonClicked()
        {
            int selectedIndex = chartModule.SelectedChartPackIndex;
            await chartModule.CopyChartPackAsync(selectedIndex);
        }

        private void OnMoveUpChartPackButtonClicked() => MoveSelectedChartPack(true);
        private void OnMoveDownChartPackButtonClicked() => MoveSelectedChartPack(false);

        private void MoveSelectedChartPack(bool moveUp)
        {
            int selectedIndex = chartModule.SelectedChartPackIndex;
            if (moveUp)
                chartModule.MoveUp(selectedIndex);
            else
                chartModule.MoveDown(selectedIndex);
        }

        private void OnDeleteChartPackButtonClicked()
        {
            chartModule.DeleteChartPack(chartModule.SelectedChartPackIndex);
        }

        private void OnChartDataChanged()
        {
            if (!canvas.enabled)
                return;

            RefreshChartPackList();
            RefreshChartList();
        }

        private void RefreshChartPackList()
        {
            RefreshScrollRect(chartPackScrollRect, chartModule.RuntimeChartPacks.Count);
            UpdateChartPackActionButtonStates();
        }

        private void RefreshChartList(bool refill = false)
        {
            RuntimeChartPack chartPack = chartModule.SelectedRuntimeChartPack;
            refill |= chartPack != displayedChartPack;
            displayedChartPack = chartPack;
            RefreshScrollRect(chartScrollRect, chartPack.ChartPackData.ChartMetaDatas.Count, refill);
        }

        private static void RefreshScrollRect(LoopVerticalScrollRect scrollRect, int totalCount, bool refill = false)
        {
            if (!refill && scrollRect.totalCount == totalCount)
            {
                scrollRect.RefreshCells();
                return;
            }

            scrollRect.totalCount = totalCount;
            scrollRect.RefillCells();
        }

        private sealed class ChartListItemDataSource : LoopScrollDataSource
        {
            private readonly ChartPackSelectionPopup owner;

            public ChartListItemDataSource(ChartPackSelectionPopup owner)
            {
                this.owner = owner;
            }

            public void ProvideData(Transform itemTransform, int itemIndex)
            {
                owner.ProvideChartListItemData(itemTransform, itemIndex);
            }
        }
    }
}

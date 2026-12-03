#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using CyanStars.Chart.Loading;
using CyanStars.Chart.Tracks;
using CyanStars.Framework;
using CyanStars.Framework.File.AppPaths;
using CyanStars.Utils;
using UnityEngine;

namespace CyanStars.Chart
{
    /// <summary>
    /// 谱包与谱面数据模块
    /// </summary>
    /// <remarks>
    /// 谱包与谱面的加载数据和选中状态数据模块，以及磁盘读写门户。
    /// 注意制谱器流程需要存一份深拷贝的谱包+谱面副本用于编辑。
    /// </remarks>
    // ReSharper disable once ClassNeverInstantiated.Global // 由反射实例化
    public class ChartModule : BaseDataModule
    {
        private readonly List<RuntimeChartPack> runtimeChartPacks = new();
        private Task<IReadOnlyList<ChartPackLoadResult>>? chartPackLoadTask;
        private ChartPackDataLoader chartPackLoader = null!;

        /// <summary>
        /// 目前所有已加载的运行时谱包（只读列表）
        /// </summary>
        public IReadOnlyList<RuntimeChartPack> RuntimeChartPacks => runtimeChartPacks;

        /// <summary>
        /// 选中的谱包下标
        /// </summary>
        /// <remarks>为 null 时无法进入音游，但能在制谱器内创建新谱包</remarks>
        public int? SelectedChartPackIndex { get; private set; }

        /// <summary>
        /// 选中的音乐版本下标
        /// </summary>
        /// <remarks>为 null 时无法进入音游</remarks>
        public int? SelectedMusicVersionIndex { get; private set; }

        /// <summary>
        /// 选中的谱面下标
        /// </summary>
        /// <remarks>为 null 时将在制谱器中创建新谱面</remarks>
        public int? SelectedChartIndex { get; private set; }

        /// <summary>
        /// 当前选中的谱包
        /// </summary>
        public RuntimeChartPack? SelectedRuntimeChartPack =>
            SelectedChartPackIndex != null ? runtimeChartPacks[(int)SelectedChartPackIndex] : null;

        /// <summary>
        /// 当前加载的谱面
        /// </summary>
        public ChartData? ChartData { get; private set; }

        /// <summary>
        /// 当前选中的谱包发生了变化
        /// </summary>
        public Action<RuntimeChartPack?>? OnSelectedChartPackChanged;


        public override void OnInit()
        {
            TrackTypeRegistry.Initialize();

            chartPackLoader = new ChartPackDataLoader(GameRoot.Asset, GameRoot.File);

            string chartPacksFolderPath = GameRoot.File.GetAppPath(AppPathKind.PlayerChartPacks);
            try
            {
                Directory.CreateDirectory(chartPacksFolderPath);
            }
            catch (Exception e)
            {
                throw new InvalidOperationException($"无法创建玩家谱包目录：{chartPacksFolderPath}", e);
            }
        }


        #region 谱包加载管理

        /// <summary>
        /// 清空内存数据，从磁盘重新加载全部谱包到内存，并按 Uid 恢复选中态
        /// </summary>
        /// <returns>按加载顺序排列的每张谱包的结果，成功与失败项均包含在内</returns>
        /// <remarks>
        /// 重新扫描磁盘并替换内存中的谱包列表，只保留加载成功的谱包。原选中的谱包按 Uid 找回并重新选中，
        /// 找不到时选中第一个；没有任何可用谱包时清空选中。并发调用时复用正在进行中的加载。
        /// </remarks>
        public async Task<IReadOnlyList<ChartPackLoadResult>> LoadChartPacksFromDiskAsync()
        {
            // TODO: 考虑用 CTS
            if (chartPackLoadTask != null && !chartPackLoadTask.IsCompleted)
                return await chartPackLoadTask;

            chartPackLoadTask = LoadChartPacksFromDiskInternalAsync();
            return await chartPackLoadTask;
        }

        private async Task<IReadOnlyList<ChartPackLoadResult>> LoadChartPacksFromDiskInternalAsync()
        {
            // TODO: 后续做持久化选中状态
            string? selectedUid = SelectedRuntimeChartPack?.ChartPackData.Uid;
            string? selectedWorkspacePath = SelectedRuntimeChartPack?.WorkspacePath;

            List<ChartPackLoadResult> results = await chartPackLoader.ReloadChartPacksFromDiskAsync();

            var chartPacks = new List<RuntimeChartPack>(results.Count);
            foreach (ChartPackLoadResult result in results)
            {
                if (result.ChartPack != null)
                    chartPacks.Add(result.ChartPack);
            }

            SetRuntimeChartPacks(chartPacks);
            CancelSelectChartPackData();

            if (chartPacks.Count > 0)
                SelectChartPackData(FindChartPackIndex(chartPacks, selectedUid, selectedWorkspacePath));

            return results;
        }

        /// <summary>
        /// 查找原选中谱包在新列表中的下标
        /// </summary>
        /// <param name="chartPacks">新加载的谱包列表</param>
        /// <param name="selectedUid">原选中谱包的 Uid</param>
        /// <param name="selectedWorkspacePath">原选中谱包的工作区路径</param>
        /// <returns>原选中谱包的下标；找不到时返回 0</returns>
        /// <remarks>Uid 为空时按工作区路径查找，用于兼容尚未写入 Uid 的谱包</remarks>
        private static int FindChartPackIndex(
            IReadOnlyList<RuntimeChartPack> chartPacks,
            string? selectedUid,
            string? selectedWorkspacePath
        )
        {
            if (!string.IsNullOrEmpty(selectedUid))
            {
                for (int i = 0; i < chartPacks.Count; i++)
                {
                    if (string.Equals(chartPacks[i].ChartPackData.Uid, selectedUid, StringComparison.Ordinal))
                        return i;
                }

                return 0;
            }

            if (!string.IsNullOrEmpty(selectedWorkspacePath))
            {
                for (int i = 0; i < chartPacks.Count; i++)
                {
                    if (PathUtil.PathEquals(chartPacks[i].WorkspacePath, selectedWorkspacePath))
                        return i;
                }
            }

            return 0;
        }

        /// <summary>
        /// 用已加载成功的谱包替换当前全部谱包
        /// </summary>
        /// <param name="chartPacks">已加载成功的谱包，顺序即展示顺序</param>
        /// <remarks>只替换内存列表：不调整选中下标、不写磁盘、不刷新界面，调用方按需继续处理</remarks>
        public void SetRuntimeChartPacks(IReadOnlyList<RuntimeChartPack> chartPacks)
        {
            runtimeChartPacks.Clear();
            runtimeChartPacks.AddRange(chartPacks);
        }

        /// <summary>
        /// 向列表追加一张已加载成功的谱包
        /// </summary>
        /// <param name="chartPack">已加载成功的谱包</param>
        public void AddChartPack(RuntimeChartPack chartPack)
        {
            runtimeChartPacks.Add(chartPack);
        }

        /// <summary>
        /// 用已加载成功的谱包替换列表中指定位置的谱包
        /// </summary>
        /// <param name="index">要替换的谱包下标</param>
        /// <param name="chartPack">已加载成功的谱包</param>
        public void ReplaceChartPack(int index, RuntimeChartPack chartPack)
        {
            runtimeChartPacks[index] = chartPack;
        }

        /// <summary>
        /// 把外部谱包目录复制进玩家谱包目录
        /// </summary>
        /// <param name="sourceFolderPath">外部谱包目录的绝对路径（谱包索引文件所在目录），仅支持普通本地路径</param>
        /// <param name="copiedChartPackFilePath">复制后的谱包索引文件绝对路径</param>
        /// <returns>是否复制成功</returns>
        /// <remarks>
        /// <para>已存在同名谱包目录时依次追加 (1)、(2) 等后缀</para>
        /// <para>不允许导入已位于游戏数据目录内的谱包</para>
        /// </remarks>
        public bool TryCopyChartPackToPlayerFolder(string sourceFolderPath, out string copiedChartPackFilePath)
        {
            copiedChartPackFilePath = "";

            if (string.IsNullOrEmpty(sourceFolderPath) || !Directory.Exists(sourceFolderPath))
            {
                Debug.LogError($"要导入的谱包目录不存在：{sourceFolderPath}");
                return false;
            }

            string sourceChartPackFilePath = PathUtil.Combine(sourceFolderPath, ChartPackDataLoader.ChartPackFileName);
            if (!File.Exists(sourceChartPackFilePath))
            {
                Debug.LogError($"要导入的谱包目录里没有 {ChartPackDataLoader.ChartPackFileName}：{sourceFolderPath}");
                return false;
            }

            string sourceFolderName = PathUtil.GetName(sourceFolderPath);
            if (string.IsNullOrEmpty(sourceFolderName))
            {
                Debug.LogError($"无法获取谱包目录的名称：{sourceFolderPath}");
                return false;
            }

            string targetFolderPath = PathUtil.Combine(
                GameRoot.File.GetAppPath(AppPathKind.PlayerChartPacks), sourceFolderName);

            // 导入的方向性校验由 FileManager 统一完成，失败原因见日志
            if (!GameRoot.File.TryImportFolder(sourceFolderPath, targetFolderPath, out string copiedFolderPath, out _))
                return false;

            copiedChartPackFilePath = PathUtil.Combine(copiedFolderPath, ChartPackDataLoader.ChartPackFileName);
            return true;
        }

        #endregion

        #region 谱包顺序管理

        /// <summary>
        /// 判断一个谱包能否向上移动一位
        /// </summary>
        /// <param name="index">谱包下标</param>
        /// <returns>能否移动；内置谱包或已在顶部时返回 false</returns>
        public bool CanMoveUp(int index) => CanReorderChartPack(index, index - 1);

        /// <summary>
        /// 判断一个谱包能否向下移动一位
        /// </summary>
        /// <param name="index">谱包下标</param>
        /// <returns>能否移动；内置谱包或已在底部时返回 false</returns>
        public bool CanMoveDown(int index) => CanReorderChartPack(index, index + 1);

        /// <summary>
        /// 将一个玩家谱包向上移动一位
        /// </summary>
        /// <param name="index">谱包下标</param>
        /// <returns>是否移动；无法移动时返回 false</returns>
        /// <remarks>只调整内存中的顺序，调用 <see cref="TrySaveChartPackOrder"/> 写入顺序文件；选中的谱包下标会跟随移动</remarks>
        public bool MoveUp(int index) => ReorderChartPack(index, index - 1);

        /// <summary>
        /// 将一个玩家谱包向下移动一位
        /// </summary>
        /// <param name="index">谱包下标</param>
        /// <returns>是否移动；无法移动时返回 false</returns>
        /// <remarks>只调整内存中的顺序，调用 <see cref="TrySaveChartPackOrder"/> 写入顺序文件；选中的谱包下标会跟随移动</remarks>
        public bool MoveDown(int index) => ReorderChartPack(index, index + 1);

        /// <summary>
        /// 把内存中的谱包顺序写入磁盘
        /// </summary>
        /// <param name="error">失败原因；成功时为空字符串</param>
        /// <returns>是否全部保存成功</returns>
        /// <remarks>调用前只需在内存中调整顺序，本方法一次性写盘；内置谱包不写入记录</remarks>
        public bool TrySaveChartPackOrder(out string error)
        {
            var orderedPackFolderNames = new List<string>();
            foreach (RuntimeChartPack runtimeChartPack in runtimeChartPacks)
            {
                if (runtimeChartPack.IsInternal)
                    continue;

                // TODO: 底层支持多个来源，但此处仅使用了一个固定的谱包根目录；后续视需求进一步拓展重构
                string playerChartPacksFolderPath = GameRoot.File.GetAppPath(AppPathKind.PlayerChartPacks);
                if (!PathUtil.IsSubPathOf(runtimeChartPack.WorkspacePath, playerChartPacksFolderPath))
                {
                    error = $"谱包工作区不在社区谱包根目录内：{runtimeChartPack.WorkspacePath}（根目录：{playerChartPacksFolderPath}）。不允许保存。";
                    Debug.LogError($"谱包顺序保存失败：{error}");
                    return false;
                }

                orderedPackFolderNames.Add(PathUtil.GetName(runtimeChartPack.WorkspacePath));
            }

            if (!ChartPackOrderStore.TrySaveOrder(orderedPackFolderNames, out error))
            {
                Debug.LogWarning($"谱包顺序保存失败：{error}");
                return false;
            }

            return true;
        }

        /// <summary>
        /// 判断一个玩家谱包能否移动到目标位置
        /// </summary>
        /// <param name="fromIndex">谱包当前下标</param>
        /// <param name="toIndex">目标下标</param>
        /// <returns>能否移动；内置谱包或下标越界时返回 false</returns>
        public bool CanReorderChartPack(int fromIndex, int toIndex)
        {
            if (fromIndex < 0 || fromIndex >= runtimeChartPacks.Count)
                return false;

            if (toIndex < 0 || toIndex >= runtimeChartPacks.Count)
                return false;

            return !runtimeChartPacks[fromIndex].IsInternal && !runtimeChartPacks[toIndex].IsInternal;
        }

        /// <summary>
        /// 将一个玩家谱包移动到目标位置，并调整其他谱包的下标
        /// </summary>
        /// <param name="fromIndex">谱包当前下标</param>
        /// <param name="toIndex">目标下标</param>
        /// <returns>是否移动</returns>
        /// <remarks>只调整内存中的顺序，调用 <see cref="TrySaveChartPackOrder"/> 写入顺序文件；选中的谱包下标会跟随移动</remarks>
        public bool ReorderChartPack(int fromIndex, int toIndex)
        {
            if (!CanReorderChartPack(fromIndex, toIndex))
            {
                Debug.LogWarning($"谱包无法移动到目标位置：{fromIndex} -> {toIndex}");
                return false;
            }

            if (fromIndex == toIndex)
                return true;

            RuntimeChartPack chartPack = runtimeChartPacks[fromIndex];
            runtimeChartPacks.RemoveAt(fromIndex);
            runtimeChartPacks.Insert(toIndex, chartPack);

            if (SelectedChartPackIndex == fromIndex)
            {
                SelectedChartPackIndex = toIndex;
            }
            else if (fromIndex < SelectedChartPackIndex && SelectedChartPackIndex <= toIndex)
            {
                SelectedChartPackIndex -= 1;
            }
            else if (toIndex <= SelectedChartPackIndex && SelectedChartPackIndex < fromIndex)
            {
                SelectedChartPackIndex += 1;
            }

            return true;
        }

        #endregion

        #region 谱包、谱面、音乐版本选择

        /// <summary>
        /// 选择一个谱包，并自动调整选定的音乐和谱面
        /// </summary>
        /// <param name="index">新的谱包下标，为 null 时取消选择</param>
        public void SelectChartPackData(int? index)
        {
            if (SelectedChartPackIndex == index)
                return;

            SelectedChartPackIndex = index;
            var runtimeChartPack = index == null ? null : RuntimeChartPacks[index.Value];

            // TODO: 记住玩家上次在此谱包中选择的音乐和谱面
            PreSelectMusicVersion(index != null && runtimeChartPack?.ChartPackData.MusicVersionDatas.Count > 0 ? 0 : null);
            PreSelectChartData(index != null && runtimeChartPack?.ChartPackData.ChartMetaDatas.Count > 0 ? 0 : null);

            OnSelectedChartPackChanged?.Invoke(runtimeChartPack);
        }

        /// <summary>
        /// 预选音乐版本，不加载
        /// </summary>
        /// <param name="index">音乐下标，为 null 时取消选择音乐</param>
        public void PreSelectMusicVersion(int? index)
        {
            if (index == null)
            {
                SelectedMusicVersionIndex = index;
                return;
            }

            if (SelectedRuntimeChartPack == null)
            {
                Debug.LogError("尚未选择谱包，无法根据选择音乐。");
                return;
            }

            if (index.Value < 0 || index.Value > SelectedRuntimeChartPack.ChartPackData.MusicVersionDatas.Count - 1)
                throw new IndexOutOfRangeException("预选音乐下标越界");

            SelectedMusicVersionIndex = index;
        }

        /// <summary>
        /// 根据下标预选谱面，不加载
        /// </summary>
        /// <param name="index">谱面下标，为 null 时取消选择</param>
        public void PreSelectChartData(int? index)
        {
            if (index == null)
            {
                SelectedChartIndex = index;
                return;
            }

            if (SelectedRuntimeChartPack == null)
            {
                Debug.LogError("尚未选择谱包，无法根据选择谱面。");
                return;
            }

            if (index.Value < 0 || index.Value > SelectedRuntimeChartPack.ChartPackData.ChartMetaDatas.Count - 1)
                throw new IndexOutOfRangeException("预选谱面下标越界");

            SelectedChartIndex = index;
        }

        /// <summary>
        /// 取消选中的谱包、音乐、谱面，并卸载已加载的谱面
        /// </summary>
        public void CancelSelectChartPackData()
        {
            SelectedChartPackIndex = null;
            SelectedMusicVersionIndex = null;
            CancelSelectChartData();
        }

        /// <summary>
        /// 取消选中的谱面，并卸载已加载的谱面
        /// </summary>
        public void CancelSelectChartData()
        {
            SelectedChartIndex = null;
            ChartData = null;
        }

        #endregion

        /// <summary>
        /// 加载预选的谱面
        /// </summary>
        public async Task LoadChartDataAsync()
        {
            if (SelectedRuntimeChartPack == null)
            {
                Debug.LogError("尚未选择谱包，无法加载谱面数据。");
                return;
            }

            if (SelectedChartIndex == null)
            {
                Debug.LogError("尚未选择谱面，未加载谱面数据。");
                return;
            }

            ChartData = await ChartDataLoader.LoadAsync(SelectedRuntimeChartPack, (int)SelectedChartIndex);
        }
    }
}

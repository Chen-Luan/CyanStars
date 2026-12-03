#nullable enable

using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using CatAsset.Runtime;
using CyanStars.Framework.Asset;
using CyanStars.Framework.File;
using CyanStars.Framework.File.AppPaths;
using CyanStars.Gameplay.MusicGame;
using CyanStars.Utils;
using UnityEngine;

namespace CyanStars.Chart.Loading
{
    /// <summary>
    /// 谱包加载器 — 负责谱包的批量/增量加载和重载
    /// </summary>
    public sealed class ChartPackDataLoader
    {
        /// <summary>
        /// 谱包索引文件的文件名
        /// </summary>
        public const string ChartPackFileName = "ChartPack.json";

        /// <summary>
        /// 谱包内存放曲绘、音频等资源文件的文件夹名
        /// </summary>
        /// <remarks>谱包数据里的 <c>CoverFilePath</c>、<c>AudioFilePath</c> 是以本文件夹开头的、相对于工作区的路径</remarks>
        public const string ChartPackAssetsFolder = "Assets";

        /// <summary>
        /// 内置谱包 SO 文件路径
        /// </summary>
        private const string InternalChartPackListFilePath =
            "Assets/BundleRes/ScriptObjects/InternalMap/InternalMapList.asset";

        private readonly AssetManager AssetManager;
        private readonly FileManager FileManager;


        /// <summary>
        /// 构造函数
        /// </summary>
        /// <param name="assetManager">资源管理器</param>
        /// <param name="fileManager">文件管理器</param>
        public ChartPackDataLoader(AssetManager assetManager, FileManager fileManager)
        {
            AssetManager = assetManager;
            FileManager = fileManager;
        }


        /// <summary>
        /// 从磁盘重新加载全部谱包，包括内置和玩家谱包
        /// </summary>
        /// <returns>按加载顺序排列的每张谱包的结果，成功与失败项均包含在内</returns>
        /// <remarks>内置谱包按 SO 顺序排在最前，玩家谱包按顺序文件记录的顺序排列</remarks>
        public async Task<List<ChartPackLoadResult>> ReloadChartPacksFromDiskAsync()
        {
            var paths = new List<string>();

            using var internalListHandler = await AssetManager.LoadAssetAsync<InternalChartPackListSO>(InternalChartPackListFilePath);
            InternalChartPackListSO internalChartPackListSO = internalListHandler.Asset;
            foreach (var path in internalChartPackListSO.ChartPackFilePaths)
            {
                paths.Add(path);
            }

            int internalPacksCount = paths.Count;
            List<string> playerChartPackPaths = GetOrderedPlayerChartPackPaths();
            paths.AddRange(playerChartPackPaths);

            // 批量加载以将谱包留在内存中，后续单个加载时能直接快速获取已加载的实例并转换类型
            using var _ = await AssetManager.BatchLoadAssetAsync(paths);

            var results = new List<ChartPackLoadResult>(paths.Count);
            for (int i = 0; i < paths.Count; i++)
            {
                using AssetHandler<TextAsset> textHandler = AssetManager.LoadAssetAsync<TextAsset>(paths[i]);

                if (!textHandler.IsDone)
                    await textHandler;

                results.Add(CreateLoadResult(paths[i], textHandler.Asset?.text, i < internalPacksCount));
            }

            return results;
        }

        /// <summary>
        /// 扫描玩家谱包根目录的一级子文件夹，并交叉比对顺序文件，返回排序后的的索引文件路径列表
        /// </summary>
        /// <returns>按展示顺序排列的谱包索引文件路径列表</returns>
        private List<string> GetOrderedPlayerChartPackPaths()
        {
            // TODO: 底层支持多个来源，但此处仅使用了一个固定的谱包根目录；后续视需求进一步拓展重构
            string playerChartPacksFolderPath = FileManager.GetAppPath(AppPathKind.PlayerChartPacks);

            if (!Directory.Exists(playerChartPacksFolderPath))
                return new List<string>();

            var scannedFolderNames = new List<string>();
            foreach (string packFolderPath in Directory.EnumerateDirectories(playerChartPacksFolderPath))
            {
                string chartPackFilePath = PathUtil.Combine(packFolderPath, ChartPackFileName);
                if (File.Exists(chartPackFilePath))
                {
                    scannedFolderNames.Add(PathUtil.GetName(packFolderPath));
                }
                else
                {
                    Debug.LogWarning($"谱包文件夹 {packFolderPath} 中不存在 {ChartPackFileName}，已跳过。");
                }
            }

            IReadOnlyList<string> orderedFolderNames = ChartPackOrderStore.ApplyOrder(scannedFolderNames);

            var orderedPaths = new List<string>(orderedFolderNames.Count);
            foreach (string folderName in orderedFolderNames)
            {
                orderedPaths.Add(PathUtil.Combine(playerChartPacksFolderPath, folderName, ChartPackFileName));
            }

            return orderedPaths;
        }

        /// <summary>
        /// 从磁盘加载一张谱包（视为玩家谱包）
        /// </summary>
        /// <param name="chartPackFilePath">谱包索引文件的绝对路径</param>
        /// <returns>加载结果</returns>
        public async Task<ChartPackLoadResult> AddFromDiskAsync(string chartPackFilePath)
        {
            using var handler = await AssetManager.LoadAssetAsync<ChartPackData>(chartPackFilePath);
            return CreatePlayerLoadResult(chartPackFilePath, handler.Asset, "已增量加载谱包");
        }

        /// <summary>
        /// 从磁盘重载某个玩家谱包的数据
        /// </summary>
        /// <param name="workspacePath">谱包工作区的绝对路径</param>
        /// <returns>加载结果</returns>
        public async Task<ChartPackLoadResult> ReloadFromDiskAsync(string workspacePath)
        {
            string chartPackFilePath = PathUtil.Combine(workspacePath, ChartPackFileName);

            using var reloadHandler = await AssetManager.LoadAssetAsync<ChartPackData>(chartPackFilePath);
            return CreatePlayerLoadResult(chartPackFilePath, reloadHandler.Asset, "已增量更新谱包");
        }

        /// <summary>
        /// 创建单张谱包的加载结果
        /// </summary>
        /// <param name="chartPackFilePath">谱包索引文件的绝对路径</param>
        /// <param name="chartPackData">加载出的谱包数据；加载失败时为 null</param>
        /// <param name="successLog">加载成功时输出的日志前缀</param>
        private static ChartPackLoadResult CreatePlayerLoadResult(
            string chartPackFilePath,
            ChartPackData? chartPackData,
            string successLog
        )
        {
            if (chartPackData == null)
            {
                Debug.LogError($"无法将 {chartPackFilePath} 转换为 {nameof(ChartPackData)}，相关谱包无法加载！");
                return new ChartPackLoadResult(null, chartPackFilePath, ChartPackLoadIssue.LoadOrConvertFailed);
            }

            if (!TryGetWorkspacePath(chartPackFilePath, out string workspacePath))
            {
                Debug.LogError($"谱包路径为空：{chartPackData.Title}，相关谱包无法加载！");
                return new ChartPackLoadResult(null, chartPackFilePath, ChartPackLoadIssue.LoadOrConvertFailed);
            }

            Debug.Log($"{successLog} {chartPackFilePath}");
            return new ChartPackLoadResult(
                new RuntimeChartPack(chartPackData, false, workspacePath),
                chartPackFilePath,
                null
            );
        }

        /// <summary>
        /// 创建批量加载中单张谱包的加载结果
        /// </summary>
        /// <param name="chartPackFilePath">谱包索引文件的绝对路径</param>
        /// <param name="json">谱包索引文件的内容；读取失败时为 null</param>
        /// <param name="isInternal">是否为内置谱包</param>
        private static ChartPackLoadResult CreateLoadResult(string chartPackFilePath, string? json, bool isInternal)
        {
            if (json == null)
            {
                Debug.LogError($"无法将 {chartPackFilePath} 转换为 {nameof(ChartPackData)}，相关谱包无法加载！");
                return new ChartPackLoadResult(null, chartPackFilePath, ChartPackLoadIssue.LoadOrConvertFailed);
            }

            ChartPackData? chartPackData = JsonLoadHelper.LoadData<ChartPackData>(json);

            if (chartPackData == null)
            {
                Debug.LogError($"无法将 {chartPackFilePath} 转换为 {nameof(ChartPackData)}，相关谱包无法加载！");
                return new ChartPackLoadResult(null, chartPackFilePath, ChartPackLoadIssue.LoadOrConvertFailed);
            }

            if (!TryGetWorkspacePath(chartPackFilePath, out string workspacePath))
            {
                Debug.LogError($"谱包路径为空：{chartPackData.Title}，相关谱包无法加载！");
                return new ChartPackLoadResult(null, chartPackFilePath, ChartPackLoadIssue.LoadOrConvertFailed);
            }

            ChartPackLoadIssue? issue = null;
            if (isInternal)
            {
                if (chartPackData.ChartMetaDatas.Count != 4)
                {
                    issue = ChartPackLoadIssue.InternalChartPackChartCountIncorrect;
                    Debug.LogWarning($"内置谱包的谱面数量不正确：{chartPackData.Title}，当前已允许加载，正式发布时应当修复");
                }
                else if (!IsInternalChartPackDifficultyCorrect(chartPackData))
                {
                    issue = ChartPackLoadIssue.InternalChartPackChartOrderIncorrect;
                    Debug.LogWarning($"内置谱包的难度顺序不正确：{chartPackData.Title}，当前已允许加载，正式发布时应当修复");
                }
            }

            return new ChartPackLoadResult(
                new RuntimeChartPack(chartPackData, isInternal, workspacePath),
                chartPackFilePath,
                issue
            );
        }

        /// <summary>
        /// 取谱包索引文件所在的工作区目录
        /// </summary>
        /// <param name="chartPackFilePath">谱包索引文件的绝对路径</param>
        /// <param name="workspacePath">谱包工作区的绝对路径；路径无效时为空字符串</param>
        /// <returns>能否取到工作区目录</returns>
        private static bool TryGetWorkspacePath(string chartPackFilePath, out string workspacePath)
        {
            workspacePath = Path.GetDirectoryName(PathUtil.Normalize(chartPackFilePath)) ?? string.Empty;
            return !string.IsNullOrEmpty(workspacePath);
        }

        /// <summary>
        /// 校验内置谱包的难度顺序
        /// </summary>
        /// <remarks>调用前须保证谱面数量为 4</remarks>
        private static bool IsInternalChartPackDifficultyCorrect(ChartPackData chartPackData)
        {
            return chartPackData.ChartMetaDatas[0].Difficulty == ChartDifficulty.KuiXing &&
                chartPackData.ChartMetaDatas[1].Difficulty == ChartDifficulty.QiMing &&
                chartPackData.ChartMetaDatas[2].Difficulty == ChartDifficulty.TianShu &&
                chartPackData.ChartMetaDatas[3].Difficulty == ChartDifficulty.WuYin;
        }
    }
}

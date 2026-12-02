#nullable enable

using System;
using System.Collections.Generic;
using CyanStars.Framework;
using CyanStars.Framework.Asset;
using CyanStars.Framework.File;
using CyanStars.Framework.File.AppPaths;
using CyanStars.Framework.File.Serialization;
using CyanStars.Utils;
using UnityEngine;

namespace CyanStars.Chart.Loading
{
    /// <summary>
    /// 玩家谱包顺序文件的读写
    /// </summary>
    /// <remarks>
    /// 文件位于 <c>Data/PlayerChartPackOrder.json</c>，结构为「谱包根目录 -> 有序文件夹名列表」：
    /// <code>{ "C:/.../ChartPacks": ["谱包A", "谱包B"] }</code>
    /// 内置谱包以 SO 顺序为准，不在记录范围内。
    /// 文件可随时重建，读取失败按无记录处理。
    /// </remarks>
    internal static class ChartPackOrderStore
    {
        private const string DataFolderName = "Data";
        private const string OrderFileName = "PlayerChartPackOrder.json";

        // TODO: 目前仅支持唯一的社区谱包根目录，后续支持多个根目录时改为按根目录读写。
        private static string ChartPacksRootFolderPath =>
            GameRoot.File.GetAppPath(AppPathKind.PlayerChartPacks);

        private static string OrderFilePath =>
            PathUtil.Combine(GameRoot.File.Environment.PersistentDataRoot, DataFolderName, OrderFileName);


        /// <summary>
        /// 按顺序文件排列本次扫描到的谱包文件夹
        /// </summary>
        /// <param name="scannedFolderNames">本次扫描到的谱包文件夹名</param>
        /// <returns>已保存顺序在前、新增文件夹按名称序在后的完整顺序</returns>
        /// <remarks>只读取顺序文件，不写入；已保存但本次未扫描到的文件夹会被丢弃</remarks>
        internal static List<string> ApplyOrder(IReadOnlyList<string> scannedFolderNames)
        {
            IReadOnlyList<string> savedOrder = LoadSavedOrder();
            var pendingNames = new HashSet<string>(scannedFolderNames, PathUtil.PathComparer);
            var orderedNames = new List<string>(scannedFolderNames.Count);

            // 按已保存顺序还原磁盘上的实际名称，找不到说明谱包已删除
            foreach (string savedName in savedOrder)
            {
                if (!pendingNames.TryGetValue(savedName, out string actualName))
                    continue;

                orderedNames.Add(actualName);
                pendingNames.Remove(actualName);
            }

            // 新增谱包按名称序追加到末尾
            var newNames = new List<string>(pendingNames);
            newNames.Sort(CompareFolderNames);
            orderedNames.AddRange(newNames);

            return orderedNames;
        }

        /// <summary>
        /// 保存社区谱包根目录下的谱包顺序
        /// </summary>
        /// <param name="orderedPackFolderNames">谱包文件夹名，顺序即展示顺序</param>
        /// <param name="error">失败原因；成功时为空字符串</param>
        /// <returns>是否保存成功</returns>
        /// <remarks>全部文件夹名一次性写入顺序文件</remarks>
        internal static bool TrySaveOrder(
            IReadOnlyList<string> orderedPackFolderNames,
            out string error
        )
        {
            var orders = new Dictionary<string, List<string>>(PathUtil.PathComparer)
            {
                [ChartPacksRootFolderPath] = Sanitize(orderedPackFolderNames)
            };

            if (!JsonSerializer.TrySerialize(orders, out string json))
            {
                error = "序列化玩家谱包顺序失败";
                return false;
            }

            string orderFilePath = OrderFilePath;
            if (!GameRoot.File.TryWriteTextToPath(orderFilePath, json))
            {
                error = $"保存玩家谱包顺序文件失败：{orderFilePath}";
                return false;
            }

            error = string.Empty;
            return true;
        }

        /// <summary>
        /// 读取社区谱包根目录下已保存的顺序
        /// </summary>
        /// <returns>已保存的文件夹名顺序；无记录或读取失败时返回空列表</returns>
        private static IReadOnlyList<string> LoadSavedOrder()
        {
            string orderFilePath = OrderFilePath;
            if (!FileManager.IsFileExists(orderFilePath))
                return Array.Empty<string>();

            if (!GameRoot.File.TryReadTextFromPath(orderFilePath, out string json))
            {
                Debug.LogWarning($"玩家谱包顺序文件读取失败，已按无记录处理：{orderFilePath}");
                return Array.Empty<string>();
            }

            Dictionary<string, List<string>?>? storedOrders =
                JsonLoadHelper.LoadData<Dictionary<string, List<string>?>>(json);

            if (storedOrders == null)
            {
                Debug.LogWarning($"玩家谱包顺序文件内容为空或解析失败，已按无记录处理：{orderFilePath}");
                return Array.Empty<string>();
            }

            foreach (KeyValuePair<string, List<string>?> pair in storedOrders)
            {
                if (!PathUtil.PathEquals(pair.Key, ChartPacksRootFolderPath))
                    continue;

                if (pair.Value == null)
                {
                    Debug.LogWarning($"玩家谱包顺序文件中社区谱包根目录的顺序为空，已按无记录处理：{orderFilePath}");
                    return Array.Empty<string>();
                }

                return Sanitize(pair.Value);
            }

            return Array.Empty<string>();
        }

        /// <summary>
        /// 过滤文件夹名中的空项与重复项
        /// </summary>
        /// <param name="folderNames">待过滤的文件夹名，可以包含 null 项</param>
        /// <returns>保持原顺序的文件夹名列表</returns>
        private static List<string> Sanitize(IEnumerable<string?> folderNames)
        {
            var names = new List<string>();
            var usedNames = new HashSet<string>(PathUtil.PathComparer);

            foreach (string? name in folderNames)
            {
                if (!string.IsNullOrEmpty(name) && usedNames.Add(name))
                    names.Add(name);
            }

            return names;
        }

        /// <summary>
        /// 按名称序比较文件夹名
        /// </summary>
        /// <remarks>先忽略大小写比较，仅大小写不同时回退到序数比较，保证结果确定</remarks>
        private static int CompareFolderNames(string first, string second)
        {
            int comparison = StringComparer.OrdinalIgnoreCase.Compare(first, second);
            return comparison != 0 ? comparison : StringComparer.Ordinal.Compare(first, second);
        }
    }
}
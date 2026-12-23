#nullable enable

using System;
using System.IO;
using CyanStars.Framework;
using CyanStars.Framework.File.Serialization;

namespace CyanStars.Chart.Loading
{
    /// <summary>
    /// 谱包工作区存储
    /// </summary>
    /// <remarks>面向选曲页弹窗，负责单个谱包内的文件复制、写入、删除操作</remarks>
    public static class ChartPackWorkspaceStorage
    {
        /// <summary>
        /// 写入谱包索引文件
        /// </summary>
        /// <param name="chartPackFilePath">谱包索引文件的绝对路径</param>
        /// <param name="chartPackData">要写入的谱包数据</param>
        /// <param name="error">失败时的错误信息</param>
        /// <returns>是否写入成功</returns>
        public static bool TryWriteChartPackData(
            string chartPackFilePath,
            ChartPackData chartPackData,
            out string error
        ) =>
            TryWriteJsonFile(chartPackFilePath, chartPackData, "写入谱包索引失败", out error);

        /// <summary>
        /// 删除谱包目录及其全部内容
        /// </summary>
        /// <param name="chartPackFolderPath">要删除的谱包目录路径</param>
        /// <param name="error">失败时的错误信息</param>
        /// <returns>是否删除成功</returns>
        public static bool TryDeleteChartPackFolder(string chartPackFolderPath, out string error)
        {
            try
            {
                if (Directory.Exists(chartPackFolderPath))
                    Directory.Delete(chartPackFolderPath, true);
            }
            catch (Exception e)
            {
                error = $"删除谱包目录失败：{chartPackFolderPath}（{e.Message}）";
                return false;
            }

            error = string.Empty;
            return true;
        }

        private static bool TryWriteJsonFile(string filePath, object data, string failureMessage, out string error)
        {
            if (!JsonSerializer.TrySerialize(data, out string json) ||
                !GameRoot.File.TryWriteTextToPath(filePath, json))
            {
                error = $"{failureMessage}：{filePath}";
                return false;
            }

            error = string.Empty;
            return true;
        }
    }
}

#nullable enable

namespace CyanStars.Chart.Loading
{
    /// <summary>
    /// 一次谱包加载的结果
    /// </summary>
    public readonly struct ChartPackLoadResult
    {
        /// <summary>
        /// 加载出的谱包；加载失败时为 null
        /// </summary>
        /// <remarks>内置谱包的谱面数量不正确时仍会返回谱包，并同时在 <see cref="Issue"/> 中记录问题</remarks>
        /// TODO: 后续确保内置谱包始终包含 4 个谱面
        public RuntimeChartPack? ChartPack { get; }

        /// <summary>
        /// 谱包索引文件的绝对路径
        /// </summary>
        public string ChartPackFilePath { get; }

        /// <summary>
        /// 加载问题；没有问题时为 null
        /// </summary>
        /// <remarks>加载失败时 <see cref="ChartPack"/> 为 null；内置谱包存在警告性问题时仍会返回谱包</remarks>
        public ChartPackLoadIssue? Issue { get; }


        /// <summary>
        /// 构造函数
        /// </summary>
        /// <param name="chartPack">加载出的谱包；加载失败时为 null</param>
        /// <param name="chartPackFilePath">谱包索引文件的绝对路径</param>
        /// <param name="issue">加载问题；没有问题时为 null</param>
        public ChartPackLoadResult(RuntimeChartPack? chartPack, string chartPackFilePath, ChartPackLoadIssue? issue)
        {
            ChartPack = chartPack;
            ChartPackFilePath = chartPackFilePath;
            Issue = issue;
        }
    }
}

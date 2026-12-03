namespace CyanStars.Chart.Loading
{
    /// <summary>
    /// 谱包加载问题
    /// </summary>
    public enum ChartPackLoadIssue
    {
        /// <summary>
        /// 内置谱包的谱面数量不正确
        /// </summary>
        InternalChartPackChartCountIncorrect,

        /// <summary>
        /// 谱包加载或转换失败
        /// </summary>
        LoadOrConvertFailed,
    }
}

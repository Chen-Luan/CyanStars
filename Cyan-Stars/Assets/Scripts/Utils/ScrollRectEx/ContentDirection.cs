using UnityEngine;

namespace CyanStars.Utils.ScrollRectEx
{
    /// <summary>
    /// 列表内容的排列方向。
    /// </summary>
    public enum ContentDirection
    {
        /// <summary>
        /// 内容从顶部向下排列，轴心位于顶部。
        /// </summary>
        [InspectorName("从上到下")]
        TopToBottom,

        /// <summary>
        /// 内容从底部向上排列，轴心位于底部。
        /// </summary>
        [InspectorName("从下到上")]
        BottomToTop,
    }
}

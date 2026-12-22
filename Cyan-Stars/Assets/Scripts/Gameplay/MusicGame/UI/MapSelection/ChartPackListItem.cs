#nullable enable

using System;
using CyanStars.Utils.SelectableUI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CyanStars.Gameplay.MusicGame
{
    /// <summary>
    /// 谱包管理弹窗中的谱包列表项
    /// </summary>
    [RequireComponent(typeof(SelectableStateObserver))]
    public class ChartPackListItem : Toggle
    {
        [SerializeField]
        private TMP_Text titleText = null!;

        [SerializeField]
        private TMP_Text badgeText = null!;

        private SelectableStateObserver stateObserver = null!;
        private Action<int>? onSelected;
        private int index;

        protected override void Awake()
        {
            base.Awake();

            if (titleText == null || badgeText == null)
                throw new MissingReferenceException("谱包列表项的序列化字段未在检查器中赋值");

            stateObserver = GetComponent<SelectableStateObserver>();
            onValueChanged.AddListener(OnToggleValueChanged);
        }

        public void Bind(int index, string title, bool isInternal, bool isSelected, Action<int> onSelected)
        {
            this.index = index;
            titleText.text = title;
            badgeText.gameObject.SetActive(isInternal);
            this.onSelected = onSelected;

            SetIsOnWithoutNotify(isSelected);
            stateObserver.RefreshToggleIson();
        }

        private void OnToggleValueChanged(bool isOn)
        {
            if (isOn)
            {
                onSelected?.Invoke(index);
                return;
            }

            // 已选中的谱包被再次点击时保持选中
            SetIsOnWithoutNotify(true);
            stateObserver.RefreshToggleIson();
        }
    }
}

using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>
    /// State-free view for the compact preview of generated generic space names.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MultiRoomSpaceChipPreview : MonoBehaviour
    {
        private const int MaximumNumberedChips = 6;

        [SerializeField] private TMP_Text[] numberedChipLabels = Array.Empty<TMP_Text>();
        [SerializeField] private TMP_Text moreChipLabel;
        [SerializeField] private GameObject emptyState;

        public IReadOnlyList<TMP_Text> NumberedChipLabels => numberedChipLabels;
        public TMP_Text MoreChipLabel => moreChipLabel;
        public GameObject EmptyState => emptyState;

        public void Configure(
            IReadOnlyList<TMP_Text> numberedChipLabels,
            TMP_Text moreChipLabel,
            GameObject emptyState)
        {
            if (numberedChipLabels == null)
            {
                this.numberedChipLabels = Array.Empty<TMP_Text>();
            }
            else
            {
                this.numberedChipLabels = new TMP_Text[numberedChipLabels.Count];
                for (int i = 0; i < numberedChipLabels.Count; i++)
                    this.numberedChipLabels[i] = numberedChipLabels[i];
            }

            this.moreChipLabel = moreChipLabel;
            this.emptyState = emptyState;
        }

        public void BindCount(int count, bool valid)
        {
            int visibleCount = valid ? Mathf.Min(Mathf.Max(count, 0), MaximumNumberedChips) : 0;
            for (int i = 0; i < numberedChipLabels.Length; i++)
            {
                TMP_Text label = numberedChipLabels[i];
                if (label == null)
                    continue;

                bool visible = i < visibleCount;
                DisplayRoot(label).SetActive(visible);
                if (visible)
                    label.text = $"space{i + 1}";
            }

            if (moreChipLabel != null)
            {
                bool showMore = valid && count > MaximumNumberedChips;
                DisplayRoot(moreChipLabel).SetActive(showMore);
                if (showMore)
                    moreChipLabel.text = $"+ {count - MaximumNumberedChips} more";
            }

            if (emptyState != null)
                emptyState.SetActive(!valid);
        }

        private GameObject DisplayRoot(TMP_Text label)
        {
            Transform parent = label.transform.parent;
            return parent != null && parent != transform ? parent.gameObject : label.gameObject;
        }
    }
}

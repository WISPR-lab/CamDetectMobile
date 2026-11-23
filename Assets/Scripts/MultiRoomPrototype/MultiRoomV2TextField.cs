using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>
    /// Redesign v2 text field behaviour. Tapping puts the caret at the end of any existing text
    /// (start when empty), and the purple focus border follows the field being typed in. When no
    /// field is focused, the field the presenter marks as suggested gets the border.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(TMP_InputField))]
    public sealed class MultiRoomV2TextField : MonoBehaviour
    {
        [SerializeField] private Image border;
        [SerializeField] private Color idleColor = new Color32(0xE5, 0xE7, 0xF0, 0xFF);
        [SerializeField] private Color focusColor = new Color32(0x5B, 0x4B, 0xE0, 0xFF);
        private static MultiRoomV2TextField focused;
        private TMP_InputField input;
        private bool suggested;

        public void Configure(Image borderImage, Color idle, Color focus)
        {
            border = borderImage;
            idleColor = idle;
            focusColor = focus;
        }

        public void SetSuggested(bool value)
        {
            suggested = value;
            Refresh();
        }

        private void Awake()
        {
            input = GetComponent<TMP_InputField>();
            input.onFocusSelectAll = false;
            input.onSelect.AddListener(OnFieldSelected);
            input.onDeselect.AddListener(OnFieldDeselected);
        }

        private void OnDestroy()
        {
            if (input != null)
            {
                input.onSelect.RemoveListener(OnFieldSelected);
                input.onDeselect.RemoveListener(OnFieldDeselected);
            }
            if (focused == this)
                focused = null;
        }

        private void OnDisable()
        {
            if (focused == this)
                focused = null;
        }

        private void OnFieldSelected(string _)
        {
            focused = this;
            if (isActiveAndEnabled)
                StartCoroutine(MoveCaretToEnd());
        }

        private void OnFieldDeselected(string _)
        {
            if (focused == this)
                focused = null;
        }

        private IEnumerator MoveCaretToEnd()
        {
            // The input field activates and places its caret during the frame it is tapped.
            yield return null;
            yield return null;
            if (input != null && input.isFocused)
                input.MoveTextEnd(false);
        }

        private void LateUpdate()
        {
            Refresh();
        }

        private void Refresh()
        {
            if (border == null)
                return;
            if (focused != null && !focused.isActiveAndEnabled)
                focused = null;
            bool highlighted = focused == this || (focused == null && suggested);
            border.color = highlighted ? focusColor : idleColor;
        }
    }
}

using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype
{
    /// <summary>Redesign v2: a short looping animation of a phone moving to a tag, a ripple, then a check.</summary>
    [DisallowMultipleComponent]
    public sealed class MultiRoomTagTapAnimation : MonoBehaviour
    {
        [SerializeField] private RectTransform phone;
        [SerializeField] private Image ripple;
        [SerializeField] private GameObject check;
        [SerializeField] private float restX = -60f;
        [SerializeField] private float tapX = 10f;
        [SerializeField] private float cycleSeconds = 3f;

        public void Configure(RectTransform phoneRect, Image rippleImage, GameObject checkObject, float rest, float tap)
        {
            phone = phoneRect;
            ripple = rippleImage;
            check = checkObject;
            restX = rest;
            tapX = tap;
        }

        private void OnEnable()
        {
            Apply(0f);
        }

        private void Update()
        {
            Apply(Mathf.Repeat(Time.unscaledTime, cycleSeconds));
        }

        private void Apply(float t)
        {
            if (phone == null)
                return;
            // 0 to 0.9 s move in, 0.9 to 1.7 s ripple, 1.4 to 2.4 s check, 2.4 to 3 s move back.
            float move = t < 0.9f ? Ease(t / 0.9f) : t < 2.4f ? 1f : 1f - Ease((t - 2.4f) / 0.6f);
            Vector2 position = phone.anchoredPosition;
            position.x = Mathf.Lerp(restX, tapX, move);
            phone.anchoredPosition = position;

            if (ripple != null)
            {
                float r = Mathf.Clamp01((t - 0.9f) / 0.8f);
                bool rippling = t >= 0.9f && t < 1.7f;
                ripple.gameObject.SetActive(rippling);
                ripple.rectTransform.localScale = Vector3.one * Mathf.Lerp(1f, 1.7f, r);
                Color color = ripple.color;
                color.a = Mathf.Lerp(0.45f, 0f, r);
                ripple.color = color;
            }
            if (check != null)
                check.SetActive(t >= 1.4f && t < 2.4f);
        }

        private static float Ease(float x)
        {
            x = Mathf.Clamp01(x);
            return x * x * (3f - 2f * x);
        }
    }
}

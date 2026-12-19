using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace AetherOutpost.Core
{
    /// <summary>
    /// Плавное появление / исчезновение (fade in / out) содержимого панели меню — КРОМЕ кнопок
    /// (у кнопок своя анимация UIButtonAppear) и объектов из списка «Не затухают» (например, название игры).
    ///
    /// • Появление — автоматически при включении панели (OnEnable).
    /// • Исчезновение — через UIVisibility.Hide(...): панель выключается только после окончания и fade, и анимации кнопок.
    /// Прозрачность меняется через CanvasRenderer.SetAlpha: не трогает цвета, CanvasGroup и мерцание (UIFlicker).
    /// Время — unscaled.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class UIPanelFade : MonoBehaviour
    {
        [SerializeField, Range(0.05f, 3f)] private float fadeInDuration = 0.8f;
        [SerializeField, Range(0.05f, 3f)] private float fadeOutDuration = 0.8f;

        [Tooltip("Объекты, которые НЕ затухают (вместе со всеми детьми). Например, название игры в главном меню.")]
        [SerializeField] private RectTransform[] keepVisible = new RectTransform[0];

        private readonly List<Graphic> graphics = new List<Graphic>();
        private Coroutine routine;
        private float alpha;
        private Action onHidden;

        public bool IsHiding { get; private set; }

        private void OnEnable()
        {
            CollectGraphics();
            alpha = 0f;
            ApplyAlpha();
            PlayShow();
        }

        private void OnDisable()
        {
            StopRoutine();
            IsHiding = false;

            // Следующий показ начнётся с нуля, а сами графики не должны «застрять» прозрачными.
            alpha = 1f;
            ApplyAlpha();

            Action callback = onHidden;
            onHidden = null;
            callback?.Invoke();
        }

        /// <summary>Плавное появление (также разворачивает начатое исчезновение).</summary>
        public void PlayShow()
        {
            IsHiding = false;
            onHidden = null;

            if (!isActiveAndEnabled)
            {
                return;
            }

            StartFade(1f, fadeInDuration, null);
        }

        /// <summary>Плавное исчезновение; onComplete — по окончании.</summary>
        public void PlayHide(Action onComplete)
        {
            if (!isActiveAndEnabled)
            {
                onComplete?.Invoke();
                return;
            }

            IsHiding = true;
            onHidden = onComplete;
            StartFade(0f, fadeOutDuration, () =>
            {
                IsHiding = false;
                Action callback = onHidden;
                onHidden = null;
                callback?.Invoke();
            });
        }

        private void StartFade(float target, float duration, Action onDone)
        {
            StopRoutine();
            routine = StartCoroutine(FadeRoutine(target, duration, onDone));
        }

        private IEnumerator FadeRoutine(float target, float duration, Action onDone)
        {
            float start = alpha;
            // Длительность пропорциональна оставшемуся пути — разворот на середине не «прыгает».
            float time = Mathf.Max(0.01f, duration * Mathf.Abs(target - start));
            float elapsed = 0f;

            while (elapsed < time)
            {
                yield return null;
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / time);
                alpha = Mathf.Lerp(start, target, t * t * (3f - 2f * t));
                ApplyAlpha();
            }

            alpha = target;
            ApplyAlpha();
            routine = null;
            onDone?.Invoke();
        }

        private void StopRoutine()
        {
            if (routine != null)
            {
                StopCoroutine(routine);
                routine = null;
            }
        }

        private void ApplyAlpha()
        {
            for (int i = 0; i < graphics.Count; i++)
            {
                if (graphics[i] != null)
                {
                    graphics[i].canvasRenderer.SetAlpha(alpha);
                }
            }
        }

        /// <summary>Все Graphic панели, кроме кнопок (Button / UIButtonAppear и их детей) и «Не затухают».</summary>
        private void CollectGraphics()
        {
            graphics.Clear();
            Graphic[] all = GetComponentsInChildren<Graphic>(true);

            for (int i = 0; i < all.Length; i++)
            {
                Graphic graphic = all[i];
                if (IsExcluded(graphic.transform))
                {
                    continue;
                }

                graphics.Add(graphic);
            }
        }

        private bool IsExcluded(Transform target)
        {
            for (int i = 0; i < keepVisible.Length; i++)
            {
                if (keepVisible[i] != null && target.IsChildOf(keepVisible[i]))
                {
                    return true;
                }
            }

            // Поднимаемся до панели: всё, что внутри кнопки, анимирует сама кнопка.
            for (Transform current = target; current != null; current = current.parent)
            {
                if (current.GetComponent<Button>() != null || current.GetComponent<UIButtonAppear>() != null)
                {
                    return true;
                }

                if (current == transform)
                {
                    break;
                }
            }

            return false;
        }
    }
}

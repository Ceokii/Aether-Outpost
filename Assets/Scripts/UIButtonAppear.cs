using System;
using System.Collections;
using UnityEngine;

namespace AetherOutpost.Core
{
    /// <summary>
    /// Анимация появления / исчезновения кнопки (1.0 с):
    ///  • появление: из полной невидимости и «нулевого» размера → полная видимость и исходный размер
    ///    (лёгкий «перелёт» по масштабу для живости);
    ///  • исчезновение: то же самое в обратную сторону.
    /// Появление запускается автоматически при каждом включении объекта (OnEnable).
    /// Исчезновение — через UIVisibility.Hide(...), который дожидается конца анимации и только потом выключает объект.
    /// Время — unscaled: работает и в меню паузы (Time.timeScale = 0).
    /// Совместим с UIFlicker: прозрачность перемножается.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    public sealed class UIButtonAppear : MonoBehaviour
    {
        public const float DefaultDuration = 1.0f;

        [SerializeField, Range(0.05f, 3f)] private float showDuration = DefaultDuration;
        [SerializeField, Range(0.05f, 3f)] private float hideDuration = DefaultDuration;
        [Tooltip("Лёгкий «перелёт» масштаба при появлении (как пружина).")]
        [SerializeField] private bool overshoot = true;
        [SerializeField, Range(0f, 3f)] private float overshootAmount = 1.2f;
        [Tooltip("Проигрывать появление при каждом включении объекта.")]
        [SerializeField] private bool playOnEnable = true;

        private RectTransform rectTransform;
        private Vector3 baseScale = Vector3.one;
        private CanvasGroup canvasGroup;
        private UIFlicker flicker;
        private Coroutine routine;
        private float progress = 1f;
        private bool isInitialized;

        public bool IsHiding { get; private set; }
        public float HideDuration => hideDuration;
        public float Progress => progress;

        /// <summary>Настройка из кода (UIInteractionFeedback добавляет компонент автоматически).</summary>
        public void Configure(float newShowDuration, float newHideDuration)
        {
            showDuration = Mathf.Clamp(newShowDuration, 0.05f, 3f);
            hideDuration = Mathf.Clamp(newHideDuration, 0.05f, 3f);
        }

        private void Awake()
        {
            Initialize();
        }

        private void Initialize()
        {
            if (isInitialized)
            {
                return;
            }

            rectTransform = (RectTransform)transform;
            baseScale = rectTransform.localScale.sqrMagnitude > 0.0001f ? rectTransform.localScale : Vector3.one;

            flicker = GetComponent<UIFlicker>();
            if (flicker == null)
            {
                canvasGroup = GetComponent<CanvasGroup>();
                if (canvasGroup == null)
                {
                    canvasGroup = gameObject.AddComponent<CanvasGroup>();
                }
            }

            isInitialized = true;
        }

        private void OnEnable()
        {
            Initialize();

            if (playOnEnable)
            {
                Apply(0f);
                PlayShow();
            }
        }

        private void OnDisable()
        {
            if (routine != null)
            {
                StopCoroutine(routine);
                routine = null;
            }

            IsHiding = false;

            // Возвращаем исходный вид — объект в редакторе/неактивном состоянии выглядит нормально.
            Apply(1f);
        }

        /// <summary>Появление (с текущего состояния, если прерываем исчезновение).</summary>
        public void PlayShow()
        {
            Initialize();
            IsHiding = false;

            if (!isActiveAndEnabled)
            {
                Apply(1f);
                return;
            }

            StartAnimation(1f, showDuration, null);
        }

        /// <summary>Исчезновение; onComplete вызывается в конце (объект НЕ выключается здесь).</summary>
        public void PlayHide(Action onComplete)
        {
            Initialize();

            if (!isActiveAndEnabled)
            {
                onComplete?.Invoke();
                return;
            }

            IsHiding = true;
            StartAnimation(0f, hideDuration, onComplete);
        }

        private void StartAnimation(float target, float fullDuration, Action onComplete)
        {
            if (routine != null)
            {
                StopCoroutine(routine);
            }

            routine = StartCoroutine(Animate(target, fullDuration, onComplete));
        }

        private IEnumerator Animate(float target, float fullDuration, Action onComplete)
        {
            float start = progress;

            // Если анимация прервана на середине — оставшаяся часть идёт пропорционально быстрее.
            float duration = fullDuration * Mathf.Abs(target - start);

            if (duration > 0.0001f)
            {
                float elapsed = 0f;
                while (elapsed < duration)
                {
                    yield return null;
                    elapsed += Time.unscaledDeltaTime;
                    Apply(Mathf.Lerp(start, target, Mathf.Clamp01(elapsed / duration)));
                }
            }

            Apply(target);
            routine = null;

            if (target <= 0f)
            {
                IsHiding = false;
            }

            onComplete?.Invoke();
        }

        /// <summary>
        /// p — линейный прогресс 0..1. Масштаб: ease-out-back (с перелётом) или ease-out-cubic.
        /// Прозрачность: ease-out-cubic. При исчезновении p идёт 1 → 0 — та же кривая в обратную сторону.
        /// </summary>
        private void Apply(float p)
        {
            progress = Mathf.Clamp01(p);

            float scaleFactor = overshoot ? EaseOutBack(progress, overshootAmount) : EaseOutCubic(progress);
            float alpha = EaseOutCubic(progress);

            if (rectTransform != null)
            {
                rectTransform.localScale = baseScale * Mathf.Max(0f, scaleFactor);
            }

            if (flicker != null)
            {
                flicker.AppearAlpha = alpha;
            }
            else if (canvasGroup != null)
            {
                canvasGroup.alpha = alpha;
            }
        }

        private static float EaseOutCubic(float x)
        {
            float inv = 1f - x;
            return 1f - inv * inv * inv;
        }

        private static float EaseOutBack(float x, float amount)
        {
            float c1 = amount;
            float c3 = c1 + 1f;
            float xm1 = x - 1f;
            return 1f + c3 * xm1 * xm1 * xm1 + c1 * xm1 * xm1;
        }
    }
}

using UnityEngine;

namespace AetherOutpost.Core
{
    /// <summary>
    /// Слабое «живое» мерцание UI-элемента (кнопки, панели): быстрый шум прозрачности
    /// между minAlpha и 1 + редкие короткие провалы. Через собственный CanvasGroup —
    /// не мешает нажатиям и перемножается с родительскими CanvasGroup (пауза, экран победы).
    /// Время — unscaled: мерцание живое и на паузе.
    /// ВАЖНО: вешается на КНОПКУ (или отдельный элемент), а не на корень Canvas —
    /// иначе мерцает весь экран вместе с фоном. На объекте с Canvas компонент сам отключается.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class UIFlicker : MonoBehaviour
    {
        [SerializeField, Range(0.5f, 1f)] private float minAlpha = 0.88f;
        [Tooltip("Скорость шума мерцания.")]
        [SerializeField, Range(0.5f, 30f)] private float flickerFrequency = 6f;
        [Tooltip("Редкие короткие провалы (в секунду).")]
        [SerializeField, Range(0f, 3f)] private float dropoutsPerSecond = 0.15f;
        [SerializeField, Range(0f, 1f)] private float dropoutAlpha = 0.6f;
        [SerializeField, Range(0.02f, 0.3f)] private float dropoutDuration = 0.05f;

        private CanvasGroup canvasGroup;
        private bool isBlocked;

        /// <summary>Множитель прозрачности от анимации появления/исчезновения (UIButtonAppear).</summary>
        public float AppearAlpha { get; set; } = 1f;
        private float noiseSeed;
        private float dropoutUntil;

        /// <summary>Настройка из кода (UIInteractionFeedback добавляет компонент автоматически).</summary>
        public void Configure(float newMinAlpha, float newFrequency, float newDropoutsPerSecond)
        {
            minAlpha = Mathf.Clamp(newMinAlpha, 0.5f, 1f);
            flickerFrequency = Mathf.Clamp(newFrequency, 0.5f, 30f);
            dropoutsPerSecond = Mathf.Clamp(newDropoutsPerSecond, 0f, 3f);
        }

        private void Awake()
        {
            if (GetComponent<Canvas>() != null)
            {
                Debug.LogWarning($"[UIFlicker] Компонент на объекте с Canvas ('{name}') мерцал бы весь экран, включая фон. " +
                                 "Он отключён — удалите его отсюда. Кнопкам мерцание добавляет UIInteractionFeedback.", this);
                isBlocked = true;
                enabled = false;
                return;
            }

            canvasGroup = GetComponent<CanvasGroup>();
            if (canvasGroup == null)
            {
                canvasGroup = gameObject.AddComponent<CanvasGroup>();
            }

            noiseSeed = Random.Range(0f, 1000f);
        }

        private void OnDisable()
        {
            if (canvasGroup != null && !isBlocked)
            {
                canvasGroup.alpha = AppearAlpha;
            }
        }

        private void LateUpdate()
        {
            float now = Time.unscaledTime;
            float noise = Mathf.PerlinNoise(now * flickerFrequency, noiseSeed);
            float alpha = Mathf.Lerp(minAlpha, 1f, noise);

            if (now >= dropoutUntil && Random.value < dropoutsPerSecond * Time.unscaledDeltaTime)
            {
                dropoutUntil = now + dropoutDuration;
            }

            if (now < dropoutUntil)
            {
                alpha = Mathf.Min(alpha, dropoutAlpha);
            }

            // Незаметные изменения пропускаем — меньше перестроек Canvas за кадр.
            float target = alpha * Mathf.Clamp01(AppearAlpha);
            if (Mathf.Abs(canvasGroup.alpha - target) > 0.01f || target <= 0f || target >= 1f)
            {
                canvasGroup.alpha = target;
            }
        }
    }
}

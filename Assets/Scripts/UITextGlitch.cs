using TMPro;
using UnityEngine;

namespace AetherOutpost.Gameplay
{
    /// <summary>
    /// Визуальный «глитч» для текстов по центру (NarrativeText, CenterMessageText):
    /// очень быстрые мелкие рывки влево/вправо + лёгкое мерцание прозрачности с редкими провалами.
    /// Вешается прямо на объект с TMP_Text. Работает на неscaled-времени — живой и на паузе.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    public sealed class UITextGlitch : MonoBehaviour
    {
        [Header("Jitter (рывки по X)")]
        [Tooltip("Максимальное смещение по горизонтали в пикселях Canvas (1080×1920).")]
        [SerializeField, Range(0f, 20f)] private float jitterAmplitude = 3f;
        [Tooltip("Смен позиции в секунду — чем больше, тем «нервнее».")]
        [SerializeField, Range(5f, 60f)] private float jitterRate = 28f;
        [Tooltip("Небольшая вертикальная составляющая (доля от горизонтальной).")]
        [SerializeField, Range(0f, 1f)] private float verticalFactor = 0.15f;

        [Header("Flicker (мерцание)")]
        [Tooltip("Минимальная прозрачность при обычном мерцании.")]
        [SerializeField, Range(0f, 1f)] private float minAlpha = 0.78f;
        [SerializeField, Range(1f, 40f)] private float flickerFrequency = 18f;
        [Tooltip("Вероятность короткого провала яркости в секунду.")]
        [SerializeField, Range(0f, 5f)] private float dropoutsPerSecond = 0.8f;
        [SerializeField, Range(0f, 1f)] private float dropoutAlpha = 0.35f;
        [SerializeField, Range(0.02f, 0.3f)] private float dropoutDuration = 0.06f;

        private RectTransform rectTransform;
        private TMP_Text text;
        private Vector2 basePosition;
        private float nextJitterTime;
        private float dropoutUntil;
        private float noiseSeed;
        private bool hasBaseState;

        private void Awake()
        {
            rectTransform = (RectTransform)transform;
            text = GetComponent<TMP_Text>();
            noiseSeed = Random.Range(0f, 100f);
        }

        private void OnEnable()
        {
            basePosition = rectTransform.anchoredPosition;
            hasBaseState = true;
            nextJitterTime = 0f;
        }

        private void OnDisable()
        {
            if (!hasBaseState)
            {
                return;
            }

            rectTransform.anchoredPosition = basePosition;
            if (text != null)
            {
                text.canvasRenderer.SetAlpha(1f);
            }

            hasBaseState = false;
        }

        private void LateUpdate()
        {
            float now = Time.unscaledTime;

            // Рывки: новая случайная позиция jitterRate раз в секунду (дискретно — выглядит как сбой сигнала).
            if (now >= nextJitterTime)
            {
                nextJitterTime = now + 1f / jitterRate;
                float x = Random.Range(-jitterAmplitude, jitterAmplitude);
                float y = Random.Range(-jitterAmplitude, jitterAmplitude) * verticalFactor;
                rectTransform.anchoredPosition = basePosition + new Vector2(x, y);
            }

            if (text == null)
            {
                return;
            }

            // Мерцание: быстрый шум между minAlpha и 1 + редкие короткие провалы.
            float noise = Mathf.PerlinNoise(now * flickerFrequency, noiseSeed);
            float alpha = Mathf.Lerp(minAlpha, 1f, noise);

            if (now >= dropoutUntil && Random.value < dropoutsPerSecond * Time.unscaledDeltaTime)
            {
                dropoutUntil = now + dropoutDuration;
            }

            if (now < dropoutUntil)
            {
                alpha = dropoutAlpha;
            }

            // Через CanvasRenderer: прозрачность меняется без перестройки меша текста (дешевле на телефоне).
            text.canvasRenderer.SetAlpha(alpha);
        }
    }
}

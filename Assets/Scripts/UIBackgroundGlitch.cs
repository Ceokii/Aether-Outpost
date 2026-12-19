using UnityEngine;
using UnityEngine.UI;

namespace AetherOutpost.Core
{
    /// <summary>
    /// «Помехи» на фоне меню: изображение периодически размывается с разной силой (короткие всплески),
    /// с лёгким горизонтальным сдвигом на сильных всплесках.
    ///
    /// Оптимизация для телефонов: никаких шейдеров размытия в реальном времени.
    /// При старте из картинки ОДИН раз делаются две размытые копии (лёгкая и сильная) через прогрессивное
    /// уменьшение на GPU (как на экране победы). Дальше меняется только прозрачность двух наложений,
    /// а когда помех нет — наложения выключены (ноль лишней отрисовки).
    ///
    /// Вешается на объект фона с компонентом Image (Sprite: Single, не в атласе).
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Image))]
    public sealed class UIBackgroundGlitch : MonoBehaviour
    {
        [Header("Сила размытия (во сколько раз уменьшается картинка)")]
        [SerializeField, Range(2, 32)] private int lightBlurDownsample = 6;
        [SerializeField, Range(4, 64)] private int strongBlurDownsample = 20;

        [Header("Всплески помех")]
        [Tooltip("Пауза между всплесками, секунды (случайно в диапазоне).")]
        [SerializeField] private Vector2 pauseBetweenBursts = new Vector2(1.5f, 5f);
        [Tooltip("Длительность всплеска, секунды (случайно в диапазоне).")]
        [SerializeField] private Vector2 burstDuration = new Vector2(0.12f, 0.6f);
        [Tooltip("Пиковая сила всплеска 0..1 (случайно в диапазоне). 0.5 — лёгкое размытие, 1 — сильное.")]
        [SerializeField] private Vector2 burstStrength = new Vector2(0.25f, 1f);
        [Tooltip("Постоянное слабое размытие между всплесками (0 — чёткая картинка).")]
        [SerializeField, Range(0f, 0.5f)] private float baselineStrength = 0f;
        [Tooltip("Частота «дрожания» силы внутри всплеска.")]
        [SerializeField, Range(1f, 60f)] private float burstFlickerFrequency = 22f;

        [Header("Сдвиг на сильных всплесках")]
        [Tooltip("Горизонтальный сдвиг размытой копии, пиксели Canvas.")]
        [SerializeField, Range(0f, 40f)] private float glitchShiftPixels = 10f;

        private Image sourceImage;
        private RawImage lightOverlay;
        private RawImage strongOverlay;
        private Texture2D lightTexture;
        private Texture2D strongTexture;
        private float nextBurstTime;
        private float burstEndTime;
        private float burstStartTime;
        private float burstPeak;
        private float noiseSeed;
        private bool isReady;

        private void Awake()
        {
            sourceImage = GetComponent<Image>();
            noiseSeed = Random.Range(0f, 1000f);
        }

        private void Start()
        {
            Build();
            ScheduleNextBurst(Time.unscaledTime);
        }

        private void OnDestroy()
        {
            ReleaseTexture(ref lightTexture);
            ReleaseTexture(ref strongTexture);
        }

        private void OnDisable()
        {
            SetOverlay(lightOverlay, 0f, 0f);
            SetOverlay(strongOverlay, 0f, 0f);
        }

        private void Build()
        {
            Sprite sprite = sourceImage.sprite;
            if (sprite == null || sprite.texture == null)
            {
                Debug.LogWarning("[UIBackgroundGlitch] У Image нет спрайта — помехи отключены.", this);
                enabled = false;
                return;
            }

            Texture2D texture = sprite.texture;
            Rect rect = sprite.textureRect;
            var uv = new Rect(rect.x / texture.width, rect.y / texture.height, rect.width / texture.width, rect.height / texture.height);

            lightTexture = CreateBlurred(texture, uv, lightBlurDownsample);
            strongTexture = CreateBlurred(texture, uv, strongBlurDownsample);

            lightOverlay = CreateOverlay("Glitch_LightBlur", lightTexture);
            strongOverlay = CreateOverlay("Glitch_StrongBlur", strongTexture);

            isReady = true;
        }

        private void LateUpdate()
        {
            if (!isReady)
            {
                return;
            }

            float now = Time.unscaledTime;
            float strength = baselineStrength;
            float shift = 0f;

            if (now >= nextBurstTime && now < burstEndTime)
            {
                // Огибающая всплеска (быстро вверх — вниз) × дрожание шума.
                float t = Mathf.InverseLerp(burstStartTime, burstEndTime, now);
                float envelope = Mathf.Sin(t * Mathf.PI);
                float jitter = Mathf.Lerp(0.55f, 1f, Mathf.PerlinNoise(now * burstFlickerFrequency, noiseSeed));
                strength = Mathf.Max(strength, burstPeak * envelope * jitter);

                if (strength > 0.6f)
                {
                    shift = (Mathf.PerlinNoise(noiseSeed, now * burstFlickerFrequency) - 0.5f) * 2f * glitchShiftPixels;
                }
            }
            else if (now >= burstEndTime)
            {
                ScheduleNextBurst(now);
            }

            // 0..0.5 — проявляется лёгкое размытие; 0.5..1 — поверх него сильное.
            float lightAlpha = Mathf.Clamp01(strength * 2f);
            float strongAlpha = Mathf.Clamp01((strength - 0.5f) * 2f);

            SetOverlay(lightOverlay, lightAlpha, shift * 0.5f);
            SetOverlay(strongOverlay, strongAlpha, shift);
        }

        private void ScheduleNextBurst(float now)
        {
            nextBurstTime = now + Random.Range(pauseBetweenBursts.x, Mathf.Max(pauseBetweenBursts.x, pauseBetweenBursts.y));
            burstStartTime = nextBurstTime;
            burstEndTime = nextBurstTime + Random.Range(burstDuration.x, Mathf.Max(burstDuration.x, burstDuration.y));
            burstPeak = Random.Range(burstStrength.x, Mathf.Max(burstStrength.x, burstStrength.y));
        }

        private void SetOverlay(RawImage overlay, float alpha, float shiftX)
        {
            if (overlay == null)
            {
                return;
            }

            bool visible = alpha > 0.003f;
            if (overlay.enabled != visible)
            {
                overlay.enabled = visible;
            }

            if (!visible)
            {
                return;
            }

            Color baseColor = sourceImage.color;
            overlay.color = new Color(baseColor.r, baseColor.g, baseColor.b, baseColor.a * alpha);
            overlay.rectTransform.anchoredPosition = new Vector2(shiftX, 0f);
        }

        private RawImage CreateOverlay(string overlayName, Texture texture)
        {
            var go = new GameObject(overlayName, typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
            go.transform.SetParent(transform, false);

            var rectTransform = (RectTransform)go.transform;
            rectTransform.anchorMin = Vector2.zero;
            rectTransform.anchorMax = Vector2.one;
            rectTransform.offsetMin = Vector2.zero;
            rectTransform.offsetMax = Vector2.zero;
            rectTransform.SetAsFirstSibling();

            var raw = go.GetComponent<RawImage>();
            raw.texture = texture;
            raw.raycastTarget = false;
            raw.enabled = false;
            return raw;
        }

        /// <summary>
        /// Размытая копия: прогрессивное уменьшение вдвое билинейным Blit (box-фильтр) + один проход вниз/вверх.
        /// Результат копируется в обычную Texture2D (маленькую): на Android RenderTexture может потерять
        /// содержимое при сворачивании приложения, а Texture2D — нет.
        /// </summary>
        private static Texture2D CreateBlurred(Texture2D source, Rect uv, int downsample)
        {
            int width = Mathf.Max(8, Mathf.RoundToInt(source.width * uv.width));
            int height = Mathf.Max(8, Mathf.RoundToInt(source.height * uv.height));
            int targetWidth = Mathf.Max(4, width / downsample);
            int targetHeight = Mathf.Max(4, height / downsample);

            RenderTexture current = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
            current.filterMode = FilterMode.Bilinear;
            Graphics.Blit(source, current, new Vector2(uv.width, uv.height), new Vector2(uv.x, uv.y));

            while (current.width / 2 >= targetWidth && current.height / 2 >= targetHeight)
            {
                RenderTexture half = RenderTexture.GetTemporary(current.width / 2, current.height / 2, 0, RenderTextureFormat.ARGB32);
                half.filterMode = FilterMode.Bilinear;
                Graphics.Blit(current, half);
                RenderTexture.ReleaseTemporary(current);
                current = half;
            }

            RenderTexture final = RenderTexture.GetTemporary(current.width, current.height, 0, RenderTextureFormat.ARGB32);
            final.filterMode = FilterMode.Bilinear;

            RenderTexture down = RenderTexture.GetTemporary(Mathf.Max(2, current.width / 2), Mathf.Max(2, current.height / 2), 0, RenderTextureFormat.ARGB32);
            down.filterMode = FilterMode.Bilinear;
            Graphics.Blit(current, down);
            Graphics.Blit(down, final);

            // Однократное копирование в Texture2D (маленькое изображение — дёшево).
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = final;
            var result = new Texture2D(final.width, final.height, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                name = $"MenuBlur_x{downsample}"
            };
            result.ReadPixels(new Rect(0, 0, final.width, final.height), 0, 0, false);
            result.Apply(false, true);
            RenderTexture.active = previous;

            RenderTexture.ReleaseTemporary(final);
            RenderTexture.ReleaseTemporary(down);
            RenderTexture.ReleaseTemporary(current);
            return result;
        }

        private static void ReleaseTexture(ref Texture2D texture)
        {
            if (texture == null)
            {
                return;
            }

            Destroy(texture);
            texture = null;
        }
    }
}

using UnityEngine;
using UnityEngine.UI;

namespace AetherOutpost.Core
{
    /// <summary>
    /// Слабое затемнение по бокам экрана (виньетка слева и справа) для главного меню.
    /// Текстура градиента строится процедурно один раз (256×1 пиксель) — без ассетов и без нагрузки.
    /// Вешается на пустой объект с RectTransform на весь экран (поверх фонов, под панелями меню).
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    public sealed class UISideVignette : MonoBehaviour
    {
        [Tooltip("Цвет затемнения.")]
        [SerializeField] private Color color = Color.black;
        [Tooltip("Непрозрачность у самого края экрана.")]
        [SerializeField, Range(0f, 1f)] private float edgeOpacity = 0.55f;
        [Tooltip("Ширина затемнения от каждого края, доля ширины экрана.")]
        [SerializeField, Range(0.05f, 0.5f)] private float width = 0.28f;
        [Tooltip("Мягкость спада (больше — плавнее и уже у края).")]
        [SerializeField, Range(0.5f, 4f)] private float falloff = 1.8f;

        private const int TextureWidth = 256;

        private RawImage rawImage;
        private Texture2D gradient;

        private void Awake()
        {
            rawImage = GetComponent<RawImage>();
            if (rawImage == null)
            {
                rawImage = gameObject.AddComponent<RawImage>();
            }

            rawImage.raycastTarget = false;
            Rebuild();
        }

        private void OnDestroy()
        {
            if (gradient != null)
            {
                Destroy(gradient);
            }
        }

        private void OnValidate()
        {
            if (Application.isPlaying && rawImage != null)
            {
                Rebuild();
            }
        }

        private void Rebuild()
        {
            if (gradient == null)
            {
                gradient = new Texture2D(TextureWidth, 1, TextureFormat.RGBA32, false)
                {
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    name = "SideVignette"
                };
            }

            var pixels = new Color32[TextureWidth];
            for (int x = 0; x < TextureWidth; x++)
            {
                float u = (x + 0.5f) / TextureWidth;
                float distanceToEdge = Mathf.Min(u, 1f - u);
                float t = Mathf.Clamp01(1f - distanceToEdge / width);
                float alpha = edgeOpacity * Mathf.Pow(t, falloff);
                pixels[x] = new Color(color.r, color.g, color.b, alpha);
            }

            gradient.SetPixels32(pixels);
            gradient.Apply(false, false);

            rawImage.texture = gradient;
            rawImage.color = Color.white;
        }
    }
}

using UnityEngine;

namespace AetherOutpost.Core
{
    /// <summary>
    /// Очень медленное плавание UI-элемента (название игры) по горизонтальному овалу вокруг исходной позиции:
    ///   x = Rx · cos(2π·t / T),  y = Ry · sin(2π·t / T)
    /// плюс едва заметное «дыхание» масштаба и наклон. Время — unscaled.
    /// Вешается на Image с названием (RectTransform).
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    public sealed class UIFloatingMotion : MonoBehaviour
    {
        [Header("Oval Path (пиксели Canvas 1080×1920)")]
        [Tooltip("Полуось овала по горизонтали.")]
        [SerializeField, Range(0f, 100f)] private float radiusX = 14f;
        [Tooltip("Полуось овала по вертикали (меньше горизонтальной — овал «лежит»).")]
        [SerializeField, Range(0f, 100f)] private float radiusY = 5f;
        [Tooltip("Время одного полного оборота по овалу, секунды. Больше — медленнее.")]
        [SerializeField, Range(2f, 60f)] private float period = 14f;
        [Tooltip("Направление: по часовой стрелке.")]
        [SerializeField] private bool clockwise = true;

        [Header("Subtle Extras")]
        [Tooltip("Амплитуда «дыхания» масштаба (0.01 = ±1%).")]
        [SerializeField, Range(0f, 0.05f)] private float scaleBreath = 0.008f;
        [Tooltip("Амплитуда покачивания, градусы.")]
        [SerializeField, Range(0f, 5f)] private float tiltDegrees = 0.4f;

        private RectTransform rectTransform;
        private Vector2 basePosition;
        private Vector3 baseScale;
        private Quaternion baseRotation;
        private float phaseOffset;
        private bool hasBase;

        private void Awake()
        {
            rectTransform = (RectTransform)transform;
        }

        private void OnEnable()
        {
            basePosition = rectTransform.anchoredPosition;
            baseScale = rectTransform.localScale;
            baseRotation = rectTransform.localRotation;
            phaseOffset = Time.unscaledTime;
            hasBase = true;
        }

        private void OnDisable()
        {
            if (!hasBase)
            {
                return;
            }

            rectTransform.anchoredPosition = basePosition;
            rectTransform.localScale = baseScale;
            rectTransform.localRotation = baseRotation;
            hasBase = false;
        }

        private void LateUpdate()
        {
            float t = Time.unscaledTime - phaseOffset;
            float angle = (clockwise ? -1f : 1f) * t / period * Mathf.PI * 2f;

            // Старт в точке (0, 0) относительно исходной позиции: смещение Rx·(cos−1), без рывка.
            var offset = new Vector2(radiusX * (Mathf.Cos(angle) - 1f), radiusY * Mathf.Sin(angle));
            rectTransform.anchoredPosition = basePosition + offset;

            float breath = 1f + scaleBreath * Mathf.Sin(angle * 2f + 0.7f);
            rectTransform.localScale = baseScale * breath;

            rectTransform.localRotation = baseRotation * Quaternion.Euler(0f, 0f, tiltDegrees * Mathf.Sin(angle + 1.3f));
        }
    }
}

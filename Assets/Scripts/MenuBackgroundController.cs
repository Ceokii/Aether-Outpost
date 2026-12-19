using UnityEngine;

namespace AetherOutpost.Core
{
    /// <summary>
    /// Фоны главного меню:
    ///  • основной фон — всегда снизу;
    ///  • фон сюжета — поверх основного, плавно проявляется, когда на экране текст перед уровнем
    ///    или итоговый текст («Результат Расследования»), и плавно гаснет при возврате в меню.
    /// Привязано к видимости панели сюжета: фон появляется ВМЕСТЕ с текстом (после анимации смены панелей),
    /// а не в момент нажатия кнопки. Время — unscaled.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MenuBackgroundController : MonoBehaviour
    {
        [Tooltip("Панель сюжета (NarrativePanel). Пока она видна — показан фон сюжета.")]
        [SerializeField] private GameObject narrativePanel;

        [Tooltip("Корень фона сюжета (Image + CanvasGroup). CanvasGroup добавится сам, если его нет.")]
        [SerializeField] private GameObject narrativeBackground;

        [Tooltip("Время проявления / угасания фона сюжета, секунды.")]
        [SerializeField, Range(0.05f, 3f)] private float fadeDuration = 0.8f;

        private CanvasGroup narrativeGroup;
        private float alpha;
        private bool initialized;

        private void Awake()
        {
            if (narrativeBackground == null)
            {
                Debug.LogWarning("[MenuBackgroundController] Не назначен фон сюжета (Narrative Background).", this);
                enabled = false;
                return;
            }

            narrativeGroup = narrativeBackground.GetComponent<CanvasGroup>();
            if (narrativeGroup == null)
            {
                narrativeGroup = narrativeBackground.AddComponent<CanvasGroup>();
            }

            // Фон не перехватывает нажатия.
            narrativeGroup.interactable = false;
            narrativeGroup.blocksRaycasts = false;
        }

        private void LateUpdate()
        {
            bool showNarrative = narrativePanel != null && narrativePanel.activeInHierarchy;
            float target = showNarrative ? 1f : 0f;

            if (!initialized)
            {
                // Первый кадр сцены — без анимации (например, вернулись в меню сразу на сюжетный фрейм).
                alpha = target;
                initialized = true;
            }
            else if (!Mathf.Approximately(alpha, target))
            {
                alpha = Mathf.MoveTowards(alpha, target, Time.unscaledDeltaTime / fadeDuration);
            }
            else if (alpha <= 0f && !narrativeBackground.activeSelf)
            {
                return;
            }

            // Плавная кривая (smoothstep) для мягкого проявления.
            narrativeGroup.alpha = alpha * alpha * (3f - 2f * alpha);

            // Полностью скрытый фон выключается — ноль затрат на отрисовку.
            bool shouldBeActive = alpha > 0.001f;
            if (narrativeBackground.activeSelf != shouldBeActive)
            {
                narrativeBackground.SetActive(shouldBeActive);
            }
        }
    }
}

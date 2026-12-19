using System.Collections;
using AetherOutpost.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AetherOutpost.Gameplay
{
    /// <summary>
    /// UI-слой AR-сцены (Module 2.1 / 3.2 / 3.3). Только отображение, без игровой логики:
    /// текст задачи, номер уровня, прицел, кнопка «Выбрать Позицию», подсказка сканирования,
    /// центральное сообщение и диалоговое окно сюжетных реплик.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ARHudController : MonoBehaviour
    {
        [Header("Top-Center")]
        [SerializeField] private TMP_Text taskText;
        [SerializeField] private TMP_Text levelText;

        [Header("Level Text Lift (когда пропадает текст задачи)")]
        [Tooltip("На сколько пикселей Canvas поднимается LevelText, когда TaskText исчезает (перед сюжетными репликами).")]
        [SerializeField] private float levelTextLiftOffset = 40f;
        [Tooltip("Длительность плавного подъёма/возврата LevelText, секунды.")]
        [SerializeField, Min(0.01f)] private float levelTextLiftDuration = 1.5f;

        [Header("Center Screen Reticle")]
        [SerializeField] private Image reticleImage;
        [SerializeField] private Color reticleDefaultColor = Color.white;

        [Header("Bottom-Center Placement Button")]
        [SerializeField] private Button placePositionButton;

        [Header("Scanning Hint (необязательно)")]
        [Tooltip("Подсказка «Наведите камеру на пол», видна, пока луч из центра экрана не попадает в плоскость.")]
        [SerializeField] private GameObject scanningHint;

        [Header("Center Message")]
        [SerializeField] private GameObject centerMessageRoot;
        [SerializeField] private TMP_Text centerMessageText;

        [Header("Narrative Dialog")]
        [SerializeField] private GameObject narrativeDialogRoot;
        [SerializeField] private TMP_Text narrativeDialogText;

        private Coroutine timedMessageRoutine;
        private Coroutine levelLiftRoutine;
        private RectTransform levelTextRect;
        private Vector2 levelTextBasePosition;
        private bool levelTextLifted;

        public Button PlacePositionButton => placePositionButton;

        private void Awake()
        {
            if (levelText != null)
            {
                levelTextRect = levelText.rectTransform;
                levelTextBasePosition = levelTextRect.anchoredPosition;
            }

            SetCenterMessageVisible(false);
            HideNarrative();
            SetScanningHintVisible(false);
            ResetReticleColor();
        }

        #region Task & Level

        public void SetTaskText(string text)
        {
            if (taskText == null)
            {
                return;
            }

            bool visible = !string.IsNullOrEmpty(text);
            taskText.text = text;
            taskText.gameObject.SetActive(visible);

            // Задача пропала → LevelText медленно и плавно поднимается; задача вернулась → опускается обратно.
            SetLevelTextLifted(!visible);
        }

        private void SetLevelTextLifted(bool lifted)
        {
            if (levelTextRect == null || levelTextLifted == lifted)
            {
                return;
            }

            levelTextLifted = lifted;

            if (levelLiftRoutine != null)
            {
                StopCoroutine(levelLiftRoutine);
            }

            Vector2 target = levelTextBasePosition + (lifted ? new Vector2(0f, levelTextLiftOffset) : Vector2.zero);

            if (!isActiveAndEnabled)
            {
                levelTextRect.anchoredPosition = target;
                levelLiftRoutine = null;
                return;
            }

            levelLiftRoutine = StartCoroutine(MoveLevelText(target));
        }

        private IEnumerator MoveLevelText(Vector2 target)
        {
            Vector2 start = levelTextRect.anchoredPosition;
            float elapsed = 0f;

            while (elapsed < levelTextLiftDuration)
            {
                yield return null;
                elapsed += Time.deltaTime; // пауза замораживает движение
                float t = Mathf.Clamp01(elapsed / levelTextLiftDuration);
                float eased = t * t * (3f - 2f * t);
                levelTextRect.anchoredPosition = Vector2.LerpUnclamped(start, target, eased);
            }

            levelTextRect.anchoredPosition = target;
            levelLiftRoutine = null;
        }

        public void SetLevelText(string text)
        {
            if (levelText == null)
            {
                return;
            }

            levelText.text = text;
            levelText.gameObject.SetActive(!string.IsNullOrEmpty(text));
        }

        #endregion

        #region Reticle

        public void SetReticleVisible(bool visible)
        {
            if (reticleImage != null)
            {
                reticleImage.gameObject.SetActive(visible);
            }
        }

        public void SetReticleColor(Color color)
        {
            if (reticleImage != null)
            {
                reticleImage.color = color;
            }
        }

        public void ResetReticleColor()
        {
            SetReticleColor(reticleDefaultColor);
        }

        #endregion

        #region Placement Button & Scanning Hint

        /// <summary>
        /// Показ/скрытие кнопки «Выбрать Позицию» с анимацией появления/исчезновения (1.0 с).
        /// instant — без анимации (начальная раскладка сцены).
        /// </summary>
        public void SetPlacementButtonVisible(bool visible, bool instant = false)
        {
            if (placePositionButton != null)
            {
                UIVisibility.SetVisible(placePositionButton.gameObject, visible, instant);
            }
        }

        public void SetPlacementButtonInteractable(bool interactable)
        {
            if (placePositionButton != null)
            {
                placePositionButton.interactable = interactable;
            }
        }

        public void SetScanningHintVisible(bool visible)
        {
            if (scanningHint != null && scanningHint.activeSelf != visible)
            {
                scanningHint.SetActive(visible);
            }
        }

        #endregion

        #region Center Message

        public void ShowCenterMessage(string text)
        {
            StopTimedMessage();

            if (centerMessageText != null)
            {
                centerMessageText.text = text;
            }

            SetCenterMessageVisible(true);
        }

        public void HideCenterMessage()
        {
            StopTimedMessage();
            SetCenterMessageVisible(false);
        }

        /// <summary>
        /// Показывает центральное сообщение на заданное время (масштабируемое время: пауза замораживает таймер).
        /// Используется в следующих модулях («Батарея иссякла», «Девайс может быть уничтожен»).
        /// </summary>
        public void ShowCenterMessageFor(string text, float durationSeconds)
        {
            ShowCenterMessage(text);
            timedMessageRoutine = StartCoroutine(HideCenterMessageAfter(durationSeconds));
        }

        private IEnumerator HideCenterMessageAfter(float durationSeconds)
        {
            yield return new WaitForSeconds(durationSeconds);
            timedMessageRoutine = null;
            SetCenterMessageVisible(false);
        }

        private void StopTimedMessage()
        {
            if (timedMessageRoutine != null)
            {
                StopCoroutine(timedMessageRoutine);
                timedMessageRoutine = null;
            }
        }

        private void SetCenterMessageVisible(bool visible)
        {
            if (centerMessageRoot != null)
            {
                centerMessageRoot.SetActive(visible);
            }
            else if (centerMessageText != null)
            {
                centerMessageText.gameObject.SetActive(visible);
            }
        }

        #endregion

        #region Narrative Dialog

        public void ShowNarrative(string text)
        {
            if (narrativeDialogText != null)
            {
                narrativeDialogText.text = text;
            }

            if (narrativeDialogRoot != null)
            {
                narrativeDialogRoot.SetActive(true);
            }
            else if (narrativeDialogText != null)
            {
                narrativeDialogText.gameObject.SetActive(true);
            }
        }

        public void HideNarrative()
        {
            if (narrativeDialogRoot != null)
            {
                narrativeDialogRoot.SetActive(false);
            }
            else if (narrativeDialogText != null)
            {
                narrativeDialogText.gameObject.SetActive(false);
            }
        }

        #endregion
    }
}

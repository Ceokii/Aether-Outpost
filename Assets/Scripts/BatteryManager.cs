using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AetherOutpost.Gameplay
{
    /// <summary>
    /// Экономика батареи (Module 5.2).
    /// Старт: 5. Вспышка: −1. Подбор батарейки: +2 (с ограничением сверху максимумом = 5).
    /// Шкала UI: (текущий заряд / 5) · 100%, например 2 заряда → 40%.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BatteryManager : MonoBehaviour
    {
        public const int StartingCharge = 5;
        public const int PickupChargeAmount = 2;
        public const int FlashCost = 1;

        [Header("Capacity")]
        [Tooltip("Максимальный заряд. По ТЗ шкала считается от 5.")]
        [SerializeField, Min(1)] private int maxCharge = StartingCharge;
        [Tooltip("Не давать заряду превышать максимум при подборе батарейки.")]
        [SerializeField] private bool clampToMax = true;

        [Header("UI (Top-Left)")]
        [Tooltip("Image с Image Type = Filled, Fill Method = Horizontal.")]
        [SerializeField] private Image barFill;
        [Tooltip("Необязательно: текст заряда, например «3/5».")]
        [SerializeField] private TMP_Text chargeLabel;
        [SerializeField] private Color normalColor = new Color(0.3f, 0.9f, 0.4f, 1f);
        [SerializeField] private Color lowColor = new Color(0.95f, 0.75f, 0.2f, 1f);
        [SerializeField] private Color emptyColor = new Color(0.9f, 0.25f, 0.2f, 1f);
        [Tooltip("Заряд, начиная с которого шкала считается низкой.")]
        [SerializeField, Min(0)] private int lowThreshold = 1;

        private int currentCharge;

        /// <summary>(текущий заряд, максимум)</summary>
        public event Action<int, int> ChargeChanged;

        public int CurrentCharge => currentCharge;
        public int MaxCharge => maxCharge;
        public bool IsEmpty => currentCharge <= 0;

        /// <summary>Заполненность шкалы 0..1 = текущий / максимум.</summary>
        public float Normalized => maxCharge > 0 ? Mathf.Clamp01((float)currentCharge / maxCharge) : 0f;

        private void Awake()
        {
            currentCharge = Mathf.Min(StartingCharge, maxCharge);
            RefreshUi();
        }

        /// <summary>
        /// Списать заряд. false — заряда нет (0), вспышка не срабатывает.
        /// </summary>
        public bool TryConsume(int amount = FlashCost)
        {
            if (amount <= 0)
            {
                return true;
            }

            if (currentCharge < amount)
            {
                return false;
            }

            currentCharge -= amount;
            NotifyChanged();
            return true;
        }

        /// <summary>
        /// Пополнить заряд (подбор батарейки: +2).
        /// </summary>
        public void AddCharge(int amount = PickupChargeAmount)
        {
            if (amount <= 0)
            {
                return;
            }

            currentCharge += amount;
            if (clampToMax)
            {
                currentCharge = Mathf.Min(currentCharge, maxCharge);
            }

            NotifyChanged();
        }

        public void ResetCharge()
        {
            currentCharge = Mathf.Min(StartingCharge, maxCharge);
            NotifyChanged();
        }

        private void NotifyChanged()
        {
            RefreshUi();
            ChargeChanged?.Invoke(currentCharge, maxCharge);
        }

        private void RefreshUi()
        {
            float normalized = Normalized;

            if (barFill != null)
            {
                barFill.fillAmount = normalized;
                barFill.color = currentCharge <= 0
                    ? emptyColor
                    : currentCharge <= lowThreshold ? lowColor : normalColor;
            }

            if (chargeLabel != null)
            {
                chargeLabel.text = $"{currentCharge}/{maxCharge}";
            }
        }
    }
}

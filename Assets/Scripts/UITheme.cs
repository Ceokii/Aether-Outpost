using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AetherOutpost.Core
{
    /// <summary>
    /// Единый стиль интерфейса: общий шрифт и общий вид кнопок.
    /// Создаётся через Create → Aether Outpost → UI Theme и применяется ко всем сценам/префабам
    /// пунктами меню Aether Outpost → UI Theme (скрипт Editor/UIThemeTool.cs).
    /// В рантайме ничего не делает — нулевая нагрузка на телефон.
    /// </summary>
    [CreateAssetMenu(fileName = "UITheme", menuName = "Aether Outpost/UI Theme", order = 0)]
    public sealed class UITheme : ScriptableObject
    {
        [Header("Шрифт (TextMeshPro)")]
        [Tooltip("Общий TMP Font Asset (с кириллицей). Пусто — шрифт не меняется.")]
        [SerializeField] private TMP_FontAsset font;

        [Tooltip("Менять ли цвет ВСЕХ текстов (кроме текстов на кнопках — у них свой цвет ниже).")]
        [SerializeField] private bool applyTextColor;
        [SerializeField] private Color textColor = Color.white;

        [Header("Кнопки")]
        [Tooltip("Спрайт фона кнопки (лучше 9-slice: в Sprite Editor заданы Border). Пусто — спрайт не меняется.")]
        [SerializeField] private Sprite buttonSprite;
        [Tooltip("Менять ли цвета состояний кнопок.")]
        [SerializeField] private bool applyButtonColors = true;
        [SerializeField] private Color buttonNormal = new Color(1f, 1f, 1f, 1f);
        [SerializeField] private Color buttonHighlighted = new Color(0.9f, 0.95f, 1f, 1f);
        [SerializeField] private Color buttonPressed = new Color(0.65f, 0.75f, 0.85f, 1f);
        [SerializeField] private Color buttonSelected = new Color(0.9f, 0.95f, 1f, 1f);
        [SerializeField] private Color buttonDisabled = new Color(0.6f, 0.6f, 0.6f, 0.5f);
        [SerializeField, Range(0f, 1f)] private float buttonFadeDuration = 0.1f;

        [Tooltip("Менять ли цвет текста на кнопках.")]
        [SerializeField] private bool applyButtonTextColor = true;
        [SerializeField] private Color buttonTextColor = Color.white;

        public TMP_FontAsset Font => font;
        public bool ApplyTextColor => applyTextColor;
        public Color TextColor => textColor;
        public Sprite ButtonSprite => buttonSprite;
        public bool ApplyButtonColors => applyButtonColors;
        public bool ApplyButtonTextColor => applyButtonTextColor;
        public Color ButtonTextColor => buttonTextColor;

        public ColorBlock BuildButtonColors()
        {
            ColorBlock block = ColorBlock.defaultColorBlock;
            block.normalColor = buttonNormal;
            block.highlightedColor = buttonHighlighted;
            block.pressedColor = buttonPressed;
            block.selectedColor = buttonSelected;
            block.disabledColor = buttonDisabled;
            block.colorMultiplier = 1f;
            block.fadeDuration = buttonFadeDuration;
            return block;
        }
    }
}

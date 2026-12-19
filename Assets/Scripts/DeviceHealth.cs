using System;
using System.Collections;
using AetherOutpost.Core;
using UnityEngine;
using UnityEngine.Events;

namespace AetherOutpost.Gameplay
{
    /// <summary>
    /// Здоровье Девайса (Module 3.4). Каждая атака врага снимает 1 HP:
    ///   3 HP (State 0) — поле зелёное;
    ///   2 HP (State 1, первая атака) — жёлтое + SFX атаки;
    ///   1 HP (State 2, вторая атака) — красное + SFX атаки + «Девайс может быть уничтожен» на 2.0 с;
    ///   0 HP (State 3, третья атака) — поле исчезает, все враги улетают вверх, музыка
    ///   полностью останавливается, GameManager.ReportDefeat(); через 3.0 с за 0.5 с проявляется
    ///   размытый экран «Девайс уничтожен» с кнопками «Начать Заново» / «В Меню».
    /// Цвет по оставшимся HP: максимум — зелёный, 1 HP — красный, между ними — жёлтый.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DeviceHealth : MonoBehaviour
    {
        public const string CriticalWarningText = "Девайс может быть уничтожен";
        public const float CriticalWarningDuration = 2.0f;
        public const float FatalScreenDelay = 3.0f;

        [Header("Health")]
        [Tooltip("По ТЗ — 3 (три состояния после атак: жёлтый, красный, уничтожение).")]
        [SerializeField, Min(1)] private int maxHitPoints = 3;

        [Header("Field Colors")]
        [SerializeField] private Color fullHealthColor = Color.green;
        [SerializeField] private Color damagedColor = Color.yellow;
        [SerializeField] private Color criticalColor = Color.red;

        [Header("Field Flicker")]
        [Tooltip("Мерцание жёлтого поля (слабое).")]
        [SerializeField, Range(0f, 1f)] private float damagedFlicker = 0.3f;
        [Tooltip("Мерцание красного поля (сильное, очень заметное).")]
        [SerializeField, Range(0f, 1f)] private float criticalFlicker = 0.85f;

        [Header("Critical Slowdown")]
        [Tooltip("Красное поле: музыка и SFX замедляются на 33% (через GameManager и AudioMixer).")]
        [SerializeField] private bool slowAudioWhenCritical = true;

        [Header("References")]
        [SerializeField] private ARPlacementManager placementManager;
        [SerializeField] private ARHudController hud;
        [SerializeField] private EndScreenController endScreen;

        [Header("Events")]
        [SerializeField] private UnityEvent onDamaged = new UnityEvent();
        [SerializeField] private UnityEvent onDestroyed = new UnityEvent();

        private DeviceFieldVisual field;
        private DeviceController deviceController;
        private Transform deviceRoot;
        private int currentHitPoints;
        private bool isDestroyed;

        /// <summary>(текущие HP, максимум HP)</summary>
        public event Action<int, int> HealthChanged;

        /// <summary>Девайс уничтожен (0 HP). Спавнер по нему мгновенно убирает всех врагов.</summary>
        public event Action DeviceDestroyed;

        public int MaxHitPoints => maxHitPoints;
        public int CurrentHitPoints => currentHitPoints;
        public bool IsDestroyed => isDestroyed;

        /// <summary>Номер состояния по ТЗ: 0 — целый, 1 — после первой атаки и т.д.</summary>
        public int DamageState => maxHitPoints - currentHitPoints;

        private void Awake()
        {
            currentHitPoints = maxHitPoints;
        }

        private void OnEnable()
        {
            if (placementManager != null)
            {
                placementManager.DeviceSpawned += OnDeviceSpawned;
            }
        }

        private void OnDisable()
        {
            if (placementManager != null)
            {
                placementManager.DeviceSpawned -= OnDeviceSpawned;
            }
        }

        private void Start()
        {
            if (placementManager == null)
            {
                Debug.LogError("[DeviceHealth] Не назначен ARPlacementManager.", this);
            }

            // На случай, если Девайс уже заспавнен до подписки.
            if (placementManager != null && placementManager.DeviceField != null && field == null)
            {
                OnDeviceSpawned(placementManager.GameplayRoot, placementManager.DeviceInstance, placementManager.DeviceField);
            }
        }

        private void OnDeviceSpawned(Transform root, GameObject device, DeviceFieldVisual deviceField)
        {
            deviceRoot = root;
            field = deviceField;
            deviceController = device != null ? device.GetComponent<DeviceController>() : null;
            currentHitPoints = maxHitPoints;
            isDestroyed = false;

            ApplyFieldColor();
            HealthChanged?.Invoke(currentHitPoints, maxHitPoints);
        }

        /// <summary>
        /// Вызывается врагом, дошедшим до Девайса. Одна атака = минус 1 HP.
        /// </summary>
        public void ReceiveAttack()
        {
            if (isDestroyed || field == null)
            {
                return;
            }

            GameManager gm = GameManager.Instance;
            if (gm != null && (gm.CurrentState == GameState.Victory || gm.CurrentState == GameState.Defeat))
            {
                return;
            }

            currentHitPoints = Mathf.Max(0, currentHitPoints - 1);
            HealthChanged?.Invoke(currentHitPoints, maxHitPoints);

            if (currentHitPoints > 0)
            {
                ApplyFieldColor();

                // SFX №11 — урон Девайсу (только 1-я и 2-я атака; на 3-й звучит Music №16).
                PlayDamageSfx();

                if (currentHitPoints == 1 && hud != null)
                {
                    hud.ShowCenterMessageFor(CriticalWarningText, CriticalWarningDuration);
                }

                onDamaged.Invoke();
                return;
            }

            BeginFatalSequence();
        }

        private void ApplyFieldColor()
        {
            if (field == null)
            {
                return;
            }

            Color color;
            float flicker;
            bool critical = false;

            if (currentHitPoints >= maxHitPoints)
            {
                color = fullHealthColor;
                flicker = 0f;
            }
            else if (currentHitPoints <= 1)
            {
                color = criticalColor;
                flicker = criticalFlicker;
                critical = true;
            }
            else
            {
                color = damagedColor;
                flicker = damagedFlicker;
            }

            // Видимость поля не трогаем: до конца сборки Девайса оно скрыто и разрастается само.
            field.SetColor(color);
            field.SetFlicker(flicker);

            GameManager gm = GameManager.Instance;
            if (slowAudioWhenCritical && gm != null)
            {
                gm.SetDangerSlowdown(critical);
            }
        }

        private void BeginFatalSequence()
        {
            isDestroyed = true;

            // Анимация Девайса (Idle) останавливается мгновенно.
            if (deviceController != null)
            {
                deviceController.Freeze();
            }

            // Поле полностью исчезает.
            field.SetVisible(false);

            // Замедление звука снимаем ДО Music №16. Саму музыку останавливает и запускает №16 GameAudio
            // (LevelAudioBridge подписан на DeviceDestroyed).
            GameManager slowdownOwner = GameManager.Instance;
            if (slowdownOwner != null)
            {
                slowdownOwner.SetDangerSlowdown(false);
            }

            // Все враги улетают вверх (EnemySpawner подписан на это событие).
            DeviceDestroyed?.Invoke();

            if (hud != null)
            {
                hud.HideCenterMessage();
                hud.HideNarrative();
            }

            GameManager gm = GameManager.Instance;
            if (gm != null)
            {
                gm.ReportDefeat();
            }

            onDestroyed.Invoke();
            StartCoroutine(ShowDefeatScreenAfterDelay());
        }

        private IEnumerator ShowDefeatScreenAfterDelay()
        {
            yield return new WaitForSeconds(FatalScreenDelay);

            if (endScreen != null)
            {
                endScreen.ShowDefeat();
            }
            else
            {
                Debug.LogError("[DeviceHealth] Не назначен EndScreenController — экран поражения не показан.", this);
            }
        }

        private void PlayDamageSfx()
        {
            GameAudio audioCenter = GameAudio.Instance;
            if (audioCenter == null)
            {
                return;
            }

            Vector3 position = deviceRoot != null ? deviceRoot.position + Vector3.up * 0.75f : transform.position;
            audioCenter.PlaySfxAt(audioCenter.Sfx11DeviceDamage, position);
        }
    }
}

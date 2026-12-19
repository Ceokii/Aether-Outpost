using System;
using System.Collections;
using AetherOutpost.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AetherOutpost.Gameplay
{
    /// <summary>
    /// Механика вспышки / фотофиксации (Module 5.1) и активация игрового UI (Module 3.3).
    ///
    /// Прицел: каждый кадр Physics.Raycast из центра AR-камеры.
    ///   Условие 1 — луч попал в хитбокс призрака (слой Enemy).
    ///   Условие 2 — дистанция от камеры до центра цели в пределах дальности вспышки.
    ///   Оба выполнены → прицел КРАСНЫЙ, иначе БЕЛЫЙ.
    ///
    /// Кнопка «Вспышка»:
    ///   заряд 0 → по центру «Батарея иссякла» на 2.0 с, вспышка не срабатывает;
    ///   иначе → заряд −1, белый экран быстро гаснет, звук затвора;
    ///           если прицел был красным → 1 урон призраку в прицеле;
    ///           гибель призрака → +1 фото (счёт ведёт EnemySpawner), UI «X/n».
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class FlashController : MonoBehaviour
    {
        private const float BaseFlashDistance = 2.5f;
        public float MaxFlashDistance { get; private set; } = BaseFlashDistance;
        public const string BatteryDepletedText = "Батарея иссякла";
        public const float BatteryDepletedMessageDuration = 2.0f;
        public const int FlashDamage = 1;

        [Header("References")]
        [SerializeField] private ARPlacementManager placementManager;
        [SerializeField] private EnemySpawner enemySpawner;
        [SerializeField] private BatteryManager batteryManager;
        [SerializeField] private ARHudController hud;
        [Tooltip("Main Camera внутри XR Origin. Если пусто — Camera.main.")]
        [SerializeField] private Camera arCamera;

        [Header("Gameplay HUD (Module 3.3)")]
        [Tooltip("Корень игрового UI: кнопка «Вспышка», счётчик «X/n», шкала «Батарея». Скрыт до конца сюжетных реплик.")]
        [SerializeField] private GameObject gameplayHudRoot;
        [SerializeField] private Button flashButton;
        [Tooltip("Текст под кнопкой: «0/n».")]
        [SerializeField] private TMP_Text photoCounterText;

        [Header("Targeting")]
        [Tooltip("Слои хитбоксов призраков. По умолчанию — слой Enemy.")]
        [SerializeField] private LayerMask enemyRaycastMask;
        [Tooltip("Дальность луча. Дистанция вспышки проверяется отдельно.")]
        [SerializeField, Min(3f)] private float raycastMaxDistance = 50f;
        [SerializeField] private Color reticleLockedColor = Color.red;

        [Header("Screen Flash (белый fade-out)")]
        [Tooltip("Image белого цвета на весь экран, Raycast Target выкл.")]
        [SerializeField] private Image screenFlashImage;
        [SerializeField, Range(0.05f, 1f)] private float screenFlashDuration = 0.3f;
        [SerializeField, Range(0f, 1f)] private float screenFlashPeakAlpha = 1f;


        private bool isActive;
        private bool isReticleLocked;
        private EnemyBase lockedEnemy;
        private Coroutine screenFlashRoutine;
        private GameManager gameManager;

        /// <summary>Вспышка сработала: (попадание по призраку, призрак уничтожен).</summary>
        public event Action<bool, bool> FlashFired;

        /// <summary>Нажата вспышка при пустой батарее.</summary>
        public event Action FlashFailedNoBattery;

        public bool IsReticleLocked => isReticleLocked;
        public EnemyBase LockedEnemy => lockedEnemy;

        #region Lifecycle

        private void Reset()
        {
            enemyRaycastMask = LayerMask.GetMask("Enemy");
        }

        private void Awake()
        {
            if (arCamera == null)
            {
                arCamera = Camera.main;
            }

            // У «Вспышки» свой звук (SFX №5) — общий звук кнопок (SFX №1) для неё отключён.
            if (flashButton != null)
            {
                UIInteractionFeedback.RegisterSilentButton(flashButton);
            }

            if (enemyRaycastMask.value == 0)
            {
                int enemyMask = LayerMask.GetMask("Enemy");
                enemyRaycastMask = enemyMask != 0 ? enemyMask : Physics.DefaultRaycastLayers;
            }

            SetGameplayHudVisible(false, true);
            SetScreenFlashAlpha(0f);
        }

        private void OnEnable()
        {
            if (flashButton != null) flashButton.onClick.AddListener(OnFlashPressed);
            if (placementManager != null) placementManager.GameplayStarted += OnGameplayStarted;

            if (enemySpawner != null)
            {
                enemySpawner.PhotosChanged += OnPhotosChanged;
                enemySpawner.TargetReached += OnTargetReached;
            }
        }

        private void OnDisable()
        {
            if (flashButton != null) flashButton.onClick.RemoveListener(OnFlashPressed);
            if (placementManager != null) placementManager.GameplayStarted -= OnGameplayStarted;

            if (enemySpawner != null)
            {
                enemySpawner.PhotosChanged -= OnPhotosChanged;
                enemySpawner.TargetReached -= OnTargetReached;
            }

            if (gameManager != null)
            {
                gameManager.StateChanged -= OnGameStateChanged;
            }
        }

        private void Start()
        {
            gameManager = GameManager.Instance;
            if (gameManager != null)
            {
                gameManager.StateChanged += OnGameStateChanged;
            }

            if (placementManager == null || enemySpawner == null || batteryManager == null || hud == null)
            {
                Debug.LogError("[FlashController] Не назначены ссылки: PlacementManager / EnemySpawner / BatteryManager / HUD.", this);
            }
        }

        private void Update()
        {
            if (!isActive)
            {
                return;
            }

            if (!IsPlaying())
            {
                SetLock(null);
                return;
            }

            UpdateTargeting();
        }

        #endregion

        #region Activation

        private void OnGameplayStarted()
        {
            MaxFlashDistance = BaseFlashDistance * placementManager.Field.Factor;
            isActive = true;
            SetGameplayHudVisible(true);

            if (flashButton != null)
            {
                flashButton.interactable = true;
            }

            int target = placementManager != null && placementManager.ActiveLevel != null
                ? placementManager.ActiveLevel.TargetPhotos
                : enemySpawner != null ? enemySpawner.TargetPhotos : 0;

            int taken = enemySpawner != null ? enemySpawner.PhotosTaken : 0;
            UpdateCounter(taken, target);
            SetLock(null);
        }

        private void OnTargetReached()
        {
            Deactivate();
        }

        private void OnGameStateChanged(GameState previous, GameState current)
        {
            if (current == GameState.Victory || current == GameState.Defeat)
            {
                Deactivate();
            }
        }

        private void Deactivate()
        {
            isActive = false;
            SetLock(null);

            if (flashButton != null)
            {
                flashButton.interactable = false;
            }
        }

        /// <summary>
        /// Игровой HUD появляется/исчезает с анимацией кнопки «Вспышка» (UIButtonAppear, 1.0 с).
        /// </summary>
        private void SetGameplayHudVisible(bool visible, bool instant = false)
        {
            GameObject target = gameplayHudRoot != null
                ? gameplayHudRoot
                : flashButton != null ? flashButton.gameObject : null;

            UIVisibility.SetVisible(target, visible, instant);
        }

        #endregion

        #region Targeting (прицел)

        private void UpdateTargeting()
        {
            if (arCamera == null)
            {
                // XR Origin включается ARSessionBootstrapper-ом позже Awake — находим камеру лениво.
                arCamera = Camera.main;
            }

            if (arCamera == null)
            {
                SetLock(null);
                return;
            }

            // Луч из центра экрана (центр вьюпорта AR-камеры).
            Ray ray = arCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));

            EnemyBase candidate = null;

            // Условие 1: попадание в хитбокс призрака.
            if (Physics.Raycast(ray, out RaycastHit hit, raycastMaxDistance, enemyRaycastMask, QueryTriggerInteraction.Collide))
            {
                EnemyBase enemy = hit.collider.GetComponentInParent<EnemyBase>();

                // Условие 2: проверяем дистанцию от камеры до центра хитбокса.
                if (enemy != null && enemy.IsTargetable &&
                    Vector3.Distance(arCamera.transform.position, enemy.HitboxCenterWorld) <= MaxFlashDistance)
                {
                    candidate = enemy;
                }
            }

            SetLock(candidate);
        }

        private void SetLock(EnemyBase enemy)
        {
            bool locked = enemy != null;
            lockedEnemy = enemy;

            if (locked == isReticleLocked)
            {
                return;
            }

            isReticleLocked = locked;

            if (hud == null)
            {
                return;
            }

            if (locked)
            {
                hud.SetReticleColor(reticleLockedColor);
            }
            else
            {
                hud.ResetReticleColor();
            }
        }

        #endregion

        #region Flash

        private void OnFlashPressed()
        {
            if (!isActive || !IsPlaying() || batteryManager == null)
            {
                return;
            }

            // Состояние прицела на момент нажатия (то, что игрок видел в этом кадре).
            bool wasLocked = isReticleLocked;
            EnemyBase target = lockedEnemy;

            // Пустая батарея: вспышка не срабатывает.
            if (!batteryManager.TryConsume(BatteryManager.FlashCost))
            {
                if (hud != null)
                {
                    hud.ShowCenterMessageFor(BatteryDepletedText, BatteryDepletedMessageDuration);
                }

                // SFX №6 — щелчок камеры без заряда.
                PlaySfx(GameAudio.Instance != null ? GameAudio.Instance.Sfx06EmptyClick : null);
                FlashFailedNoBattery?.Invoke();
                return;
            }

            PlayScreenFlash();
            // SFX №5 — вспышка камеры.
            PlaySfx(GameAudio.Instance != null ? GameAudio.Instance.Sfx05Flash : null);

            bool hitEnemy = false;
            bool killedEnemy = false;

            if (wasLocked && target != null && target.IsTargetable)
            {
                hitEnemy = true;

                // При гибели EnemyBase сам проигрывает слабую вспышку + SFX и вызывает Photographed,
                // по которому EnemySpawner увеличивает счётчик фото и сообщает PhotosChanged → «X/n».
                killedEnemy = target.ApplyFlashDamage(FlashDamage);
            }

            FlashFired?.Invoke(hitEnemy, killedEnemy);
        }

        private void PlayScreenFlash()
        {
            if (screenFlashImage == null)
            {
                return;
            }

            if (screenFlashRoutine != null)
            {
                StopCoroutine(screenFlashRoutine);
            }

            screenFlashRoutine = StartCoroutine(ScreenFlashRoutine());
        }

        private IEnumerator ScreenFlashRoutine()
        {
            float elapsed = 0f;
            SetScreenFlashAlpha(screenFlashPeakAlpha);

            while (elapsed < screenFlashDuration)
            {
                yield return null;
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / screenFlashDuration);

                // Быстрое затухание: квадратичный ease-out.
                SetScreenFlashAlpha(screenFlashPeakAlpha * (1f - t) * (1f - t));
            }

            SetScreenFlashAlpha(0f);
            screenFlashRoutine = null;
        }

        private void SetScreenFlashAlpha(float alpha)
        {
            if (screenFlashImage == null)
            {
                return;
            }

            Color c = screenFlashImage.color;
            c.a = alpha;
            screenFlashImage.color = c;
            screenFlashImage.raycastTarget = false;
            screenFlashImage.enabled = alpha > 0.001f;
        }

        #endregion

        #region Counter

        private void OnPhotosChanged(int taken, int target)
        {
            UpdateCounter(taken, target);
        }

        private void UpdateCounter(int taken, int target)
        {
            if (photoCounterText != null)
            {
                photoCounterText.text = $"{taken}/{target}";
            }
        }

        #endregion

        #region Helpers

        private bool IsPlaying()
        {
            return gameManager == null || gameManager.CurrentState == GameState.Playing;
        }

        private void PlaySfx(AudioClip clip)
        {
            if (clip == null)
            {
                return;
            }

            if (GameAudio.Instance != null)
            {
                GameAudio.Instance.PlaySfx2D(clip);
            }
        }

        #endregion
    }
}

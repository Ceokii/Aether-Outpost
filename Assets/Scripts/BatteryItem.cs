using System;
using System.Collections.Generic;
using AetherOutpost.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace AetherOutpost.Gameplay
{
    /// <summary>
    /// 3D-батарейка на полу (Module 5.2).
    /// Подбор: игрок ТАПАЕТ по модели на экране (Physics.Raycast из точки касания)
    /// на расстоянии до 2 м при полном радиусе, пропорционально меньше на малом поле.
    /// Результат: заряд +2, слабая вспышка и SFX, батарейка исчезает, спавнер запускает новый таймер по таймеру уровня.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BatteryItem : MonoBehaviour
    {
        private const float BasePickupDistance = 2f;
        public float MaxPickupDistance { get; private set; } = BasePickupDistance;

        [Header("Pickup Feedback (слабая вспышка)")]
        [SerializeField] private WeakFlashSettings pickupFlash = WeakFlashSettings.Default;

        [Header("SFX №7 — Перезарядка камеры (из префаба батарейки)")]
        [Tooltip("AudioSource на дочернем объекте префаба. Clip = SFX №7, Loop выкл, Play On Awake выкл. " +
                 "При подборе источник отсоединяется от батарейки и доигрывает звук до конца.")]
        [SerializeField] private AudioSource sfx07RechargeSource;

        [Header("Tap Raycast")]
        [SerializeField, Min(1f)] private float tapRaycastDistance = 50f;
        [Tooltip("Слои, по которым ищется попадание тапа. Попадание засчитывается, если среди хитов есть эта батарейка.")]
        [SerializeField] private LayerMask tapRaycastMask = Physics.DefaultRaycastLayers;

        [Header("Idle Animation (greybox)")]
        [SerializeField] private Transform visualRoot;
        [SerializeField] private float spinSpeedDegrees = 60f;
        [SerializeField, Min(0f)] private float bobAmplitude = 0.03f;
        [SerializeField, Min(0f)] private float bobFrequency = 1.2f;

        private readonly RaycastHit[] hitBuffer = new RaycastHit[16];
        private readonly List<RaycastResult> uiRaycastResults = new List<RaycastResult>();
        private PointerEventData uiPointerData;

        private BatteryManager batteryManager;
        private Camera arCamera;
        private Vector3 visualBaseLocalPosition;
        private Vector3 visualBaseLocalScale;
        private float animationTime;
        private bool isPickedUp;

        /// <summary>Батарейка подобрана (вызывается перед уничтожением).</summary>
        public event Action<BatteryItem> PickedUp;

        /// <summary>Тап по батарейке, но игрок вне дальности подбора (текущая дистанция).</summary>
        public event Action<float> PickupRejectedTooFar;

        public bool IsPickedUp => isPickedUp;

        private void Awake()
        {
            if (visualRoot == null)
            {
                // Первый дочерний объект без AudioSource (объект SFX №7 крутить не нужно).
                for (int i = 0; i < transform.childCount; i++)
                {
                    Transform child = transform.GetChild(i);
                    if (child.GetComponent<AudioSource>() == null)
                    {
                        visualRoot = child;
                        break;
                    }
                }
            }

            if (visualRoot != null)
            {
                visualBaseLocalPosition = visualRoot.localPosition;
                visualBaseLocalScale = visualRoot.localScale;
            }

            if (GetComponentInChildren<Collider>() == null)
            {
                Debug.LogWarning("[BatteryItem] На батарейке нет коллайдера — тап по ней невозможен.", this);
            }
        }

        /// <summary>
        /// Вызывается BatterySpawner сразу после Instantiate.
        /// </summary>
        public void Initialize(BatteryManager manager, Camera playerCamera, FieldGeometry field)
        {
            MaxPickupDistance = BasePickupDistance * field.Factor;
            if (visualRoot != null)
            {
                visualRoot.localScale = Vector3.Scale(visualBaseLocalScale, field.HorizontalScale);
            }

            batteryManager = manager;
            arCamera = playerCamera != null ? playerCamera : Camera.main;
        }

        private void Update()
        {
            AnimateIdle();

            if (isPickedUp || !IsPlaying())
            {
                return;
            }

            Pointer pointer = Pointer.current;
            if (pointer == null || !pointer.press.wasPressedThisFrame)
            {
                return;
            }

            Vector2 screenPosition = pointer.position.ReadValue();

            // Тап по UI (кнопка «Вспышка», пауза) не должен подбирать батарейку.
            if (IsPointerOverUi(screenPosition))
            {
                return;
            }

            TryPickupFromTap(screenPosition);
        }

        private void TryPickupFromTap(Vector2 screenPosition)
        {
            if (arCamera == null)
            {
                return;
            }

            // Physics.Raycast из точки касания.
            Ray ray = arCamera.ScreenPointToRay(screenPosition);
            int hitCount = Physics.RaycastNonAlloc(ray, hitBuffer, tapRaycastDistance, tapRaycastMask, QueryTriggerInteraction.Collide);

            bool tappedThisBattery = false;
            for (int i = 0; i < hitCount; i++)
            {
                Collider hitCollider = hitBuffer[i].collider;
                if (hitCollider != null && hitCollider.transform.IsChildOf(transform))
                {
                    tappedThisBattery = true;
                    break;
                }
            }

            if (!tappedThisBattery)
            {
                return;
            }

            // Как и раньше, учитываем полную дистанцию от камеры до батарейки.
            float distance = Vector3.Distance(arCamera.transform.position, transform.position);
            if (distance > MaxPickupDistance)
            {
                PickupRejectedTooFar?.Invoke(distance);
                return;
            }

            Pickup();
        }

        private void Pickup()
        {
            if (isPickedUp)
            {
                return;
            }

            isPickedUp = true;

            if (batteryManager != null)
            {
                batteryManager.AddCharge(BatteryManager.PickupChargeAmount);
            }

            Vector3 effectPosition = visualRoot != null ? visualRoot.position : transform.position;
            pickupFlash.Spawn(effectPosition);

            // SFX №7 — перезарядка камеры из префаба батарейки.
            PlayRechargeSound();

            PickedUp?.Invoke(this);
            Destroy(gameObject);
        }

        /// <summary>
        /// Источник SFX №7 отсоединяется от батарейки (она сразу исчезает), доигрывает звук и удаляется сам.
        /// </summary>
        private void PlayRechargeSound()
        {
            if (sfx07RechargeSource == null || sfx07RechargeSource.clip == null)
            {
                return;
            }

            if (sfx07RechargeSource.outputAudioMixerGroup == null && GameAudio.Instance != null)
            {
                sfx07RechargeSource.outputAudioMixerGroup = GameAudio.Instance.SfxGroup;
            }

            GameObject soundObject = sfx07RechargeSource.gameObject;
            soundObject.transform.SetParent(null, true);
            sfx07RechargeSource.loop = false;
            sfx07RechargeSource.Play();

            float lifetime = sfx07RechargeSource.clip.length / Mathf.Max(0.01f, Mathf.Abs(sfx07RechargeSource.pitch)) + 0.1f;
            Destroy(soundObject, lifetime);
        }

        /// <summary>
        /// Удаление без подбора (победа / поражение).
        /// </summary>
        public void Despawn()
        {
            if (isPickedUp)
            {
                return;
            }

            isPickedUp = true;
            Destroy(gameObject);
        }

        private void AnimateIdle()
        {
            if (visualRoot == null)
            {
                return;
            }

            animationTime += Time.deltaTime;
            visualRoot.localRotation = Quaternion.Euler(0f, animationTime * spinSpeedDegrees, 0f);
            visualRoot.localPosition = visualBaseLocalPosition +
                                       Vector3.up * (Mathf.Sin(animationTime * bobFrequency * Mathf.PI * 2f) * 0.5f + 0.5f) * bobAmplitude;
        }

        private bool IsPointerOverUi(Vector2 screenPosition)
        {
            EventSystem eventSystem = EventSystem.current;
            if (eventSystem == null)
            {
                return false;
            }

            if (uiPointerData == null)
            {
                uiPointerData = new PointerEventData(eventSystem);
            }

            uiPointerData.Reset();
            uiPointerData.position = screenPosition;
            uiRaycastResults.Clear();
            eventSystem.RaycastAll(uiPointerData, uiRaycastResults);
            return uiRaycastResults.Count > 0;
        }

        private static bool IsPlaying()
        {
            GameManager gm = GameManager.Instance;
            return gm == null || gm.CurrentState == GameState.Playing;
        }
    }
}

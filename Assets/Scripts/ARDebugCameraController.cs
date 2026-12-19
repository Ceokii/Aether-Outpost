using UnityEngine;
#if UNITY_EDITOR
using Unity.XR.CoreUtils;
using UnityEngine.InputSystem;
using UnityEngine.XR.Simulation;
#endif

namespace AetherOutpost.DebugTools
{
    /// <summary>
    /// Отладочное управление «телефоном» в Play Mode редактора (только Unity Editor).
    ///
    /// ВАЖНО — как это работает с XR Simulation (AR Foundation 6.x):
    /// «Физическое устройство» в симуляции — это скрытый объект SimulationCamera
    /// (компонент SimulationCameraPoseProvider, сцена DontDestroyOnLoad). На каждом обновлении
    /// Input System он читает свой transform и передаёт позу в нативную подсистему симуляции,
    /// которая по ней находит плоскости и двигает Main Camera через TrackedPoseDriver.
    /// Поэтому этот скрипт двигает именно SimulationCamera: для AR Foundation это
    /// неотличимо от реального перемещения телефона, и сетка пола растёт.
    /// Прямое перемещение Main Camera перезаписывается TrackedPoseDriver, а перемещение XR Origin
    /// сдвигает всё AR-пространство целиком — в обоих случаях новые плоскости не находятся.
    ///
    /// Если XR Simulation не активна (нет SimulationCamera), скрипт переходит в резервный режим:
    /// отключает TrackedPoseDriver на этой камере и двигает саму Main Camera.
    ///
    /// Управление: ПКМ (зажать) — обзор мышью с блокировкой курсора; W/A/S/D — движение;
    /// Q/E — вниз/вверх; Shift — ускорение.
    ///
    /// В сборках для Android/iOS вся логика вырезается директивой UNITY_EDITOR, а компонент
    /// удаляет сам себя в Awake (так на камере не остаётся «Missing Script»).
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Aether Outpost/Debug/AR Debug Camera Controller")]
    public sealed class ARDebugCameraController : MonoBehaviour
    {
#if UNITY_EDITOR
        private enum ControlTarget
        {
            Auto = 0,
            SimulationDevice = 1,
            MainCameraDirect = 2
        }

        private const float SimulationSearchInterval = 0.5f;

        [Header("Target")]
        [Tooltip("Auto: SimulationCamera, если XR Simulation запущена, иначе прямое управление Main Camera.")]
        [SerializeField] private ControlTarget controlTarget = ControlTarget.Auto;

        [Header("Look (ПКМ)")]
        [Tooltip("Градусов поворота на 1 пиксель движения мыши.")]
        [SerializeField, Range(0.01f, 1f)] private float lookSensitivity = 0.12f;
        [SerializeField] private bool invertY;
        [SerializeField, Range(10f, 89f)] private float pitchLimit = 85f;

        [Header("Move (WASD / Q-E)")]
        [Tooltip("Скорость ходьбы, м/с.")]
        [SerializeField, Min(0.1f)] private float moveSpeed = 1.4f;
        [Tooltip("Скорость по вертикали (Q/E), м/с.")]
        [SerializeField, Min(0.1f)] private float verticalSpeed = 1.0f;
        [Tooltip("Множитель скорости при зажатом Shift.")]
        [SerializeField, Min(1f)] private float sprintMultiplier = 3f;
        [Tooltip("Двигаться только при зажатой ПКМ (как в Scene View).")]
        [SerializeField] private bool requireRightMouseForMovement;
        [Tooltip("Двигаться даже на паузе игры (Time.timeScale = 0): телефон в реальности тоже можно носить.")]
        [SerializeField] private bool moveWhilePaused = true;

        [Header("Overlay")]
        [SerializeField] private bool showOnScreenHelp = true;

        private SimulationCameraPoseProvider simulationDevice;
        private UnityEngine.InputSystem.XR.TrackedPoseDriver trackedPoseDriver;
        private bool trackedPoseDriverWasEnabled;
        private bool trackedPoseDriverOverridden;
        private float nextSimulationSearchTime;
        private bool isLooking;
        private float yaw;
        private float pitch;
        private GUIStyle helpStyle;

        private Transform ActiveTransform
        {
            get
            {
                switch (ResolveMode())
                {
                    case ControlTarget.SimulationDevice:
                        return simulationDevice != null ? simulationDevice.transform : null;
                    case ControlTarget.MainCameraDirect:
                        return transform;
                    default:
                        return null;
                }
            }
        }

        private void Awake()
        {
            trackedPoseDriver = GetComponent<UnityEngine.InputSystem.XR.TrackedPoseDriver>();

            if (GetComponent<Camera>() == null)
            {
                Debug.LogWarning("[ARDebugCameraController] Рекомендуется вешать скрипт на Main Camera внутри XR Origin.", this);
            }

            if (GetComponentInParent<XROrigin>() == null)
            {
                Debug.LogWarning("[ARDebugCameraController] XR Origin не найден среди родителей камеры.", this);
            }
        }

        private void OnDisable()
        {
            EndLook();
            RestoreTrackedPoseDriver();
        }

        private void Update()
        {
            Keyboard keyboard = Keyboard.current;
            Mouse mouse = Mouse.current;

            if (keyboard == null || mouse == null)
            {
                return;
            }

            FindSimulationDeviceIfNeeded();
            ControlTarget mode = ResolveMode();
            ApplyTrackedPoseDriverOverride(mode == ControlTarget.MainCameraDirect);

            Transform target = ActiveTransform;
            if (target == null)
            {
                EndLook();
                return;
            }

            float deltaTime = moveWhilePaused ? Time.unscaledDeltaTime : Time.deltaTime;
            bool rightMouseHeld = mouse.rightButton.isPressed;

            // --- Обзор мышью при зажатой ПКМ ---
            if (rightMouseHeld && !isLooking)
            {
                BeginLook(target);
            }
            else if (!rightMouseHeld && isLooking)
            {
                EndLook();
            }

            Quaternion rotation = target.rotation;

            if (isLooking)
            {
                Vector2 mouseDelta = mouse.delta.ReadValue();
                yaw += mouseDelta.x * lookSensitivity;
                pitch += (invertY ? mouseDelta.y : -mouseDelta.y) * lookSensitivity;
                pitch = Mathf.Clamp(pitch, -pitchLimit, pitchLimit);
                yaw = Mathf.Repeat(yaw, 360f);
                rotation = Quaternion.Euler(pitch, yaw, 0f);
            }

            // --- Перемещение WASD + Q/E ---
            Vector3 position = target.position;
            bool movementAllowed = !requireRightMouseForMovement || rightMouseHeld;

            if (movementAllowed)
            {
                Vector3 input = Vector3.zero;
                if (keyboard.wKey.isPressed) input.z += 1f;
                if (keyboard.sKey.isPressed) input.z -= 1f;
                if (keyboard.dKey.isPressed) input.x += 1f;
                if (keyboard.aKey.isPressed) input.x -= 1f;
                if (keyboard.eKey.isPressed) input.y += 1f;
                if (keyboard.qKey.isPressed) input.y -= 1f;

                if (input.sqrMagnitude > 0f)
                {
                    bool sprint = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;
                    float multiplier = sprint ? sprintMultiplier : 1f;

                    // Горизонтальное движение по направлению взгляда без наклона (как человек с телефоном).
                    float currentYaw = rotation.eulerAngles.y;
                    Quaternion yawOnly = Quaternion.Euler(0f, currentYaw, 0f);
                    var horizontal = new Vector3(input.x, 0f, input.z);
                    if (horizontal.sqrMagnitude > 1f)
                    {
                        horizontal.Normalize();
                    }

                    position += yawOnly * horizontal * (moveSpeed * multiplier * deltaTime);
                    position += Vector3.up * (input.y * verticalSpeed * multiplier * deltaTime);
                }
            }

            // SimulationCameraPoseProvider на следующем обновлении Input System прочитает эту позу,
            // применит границы окружения (Camera Movement Bounds) и отправит её в нативную симуляцию.
            target.SetPositionAndRotation(position, rotation);
        }

        private ControlTarget ResolveMode()
        {
            switch (controlTarget)
            {
                case ControlTarget.SimulationDevice:
                    return ControlTarget.SimulationDevice;
                case ControlTarget.MainCameraDirect:
                    return ControlTarget.MainCameraDirect;
                default:
                    return IsSimulationDeviceActive() ? ControlTarget.SimulationDevice : ControlTarget.MainCameraDirect;
            }
        }

        private bool IsSimulationDeviceActive()
        {
            return simulationDevice != null && simulationDevice.isActiveAndEnabled;
        }

        private void FindSimulationDeviceIfNeeded()
        {
            if (simulationDevice != null || Time.unscaledTime < nextSimulationSearchTime)
            {
                return;
            }

            nextSimulationSearchTime = Time.unscaledTime + SimulationSearchInterval;

            // SimulationCamera создаётся подсистемой при старте AR Session и живёт в DontDestroyOnLoad.
            simulationDevice = FindFirstObjectByType<SimulationCameraPoseProvider>(FindObjectsInactive.Include);

            if (simulationDevice != null)
            {
                Debug.Log("[ARDebugCameraController] Найдена SimulationCamera — управление виртуальным устройством XR Simulation.", this);
            }
        }

        private void BeginLook(Transform target)
        {
            Vector3 euler = target.rotation.eulerAngles;
            yaw = euler.y;
            pitch = euler.x > 180f ? euler.x - 360f : euler.x;
            pitch = Mathf.Clamp(pitch, -pitchLimit, pitchLimit);

            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            isLooking = true;
        }

        private void EndLook()
        {
            if (!isLooking)
            {
                return;
            }

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            isLooking = false;
        }

        private void ApplyTrackedPoseDriverOverride(bool overrideDriver)
        {
            if (trackedPoseDriver == null)
            {
                return;
            }

            if (overrideDriver && !trackedPoseDriverOverridden)
            {
                trackedPoseDriverWasEnabled = trackedPoseDriver.enabled;
                trackedPoseDriver.enabled = false;
                trackedPoseDriverOverridden = true;
            }
            else if (!overrideDriver && trackedPoseDriverOverridden)
            {
                RestoreTrackedPoseDriver();
            }
        }

        private void RestoreTrackedPoseDriver()
        {
            if (trackedPoseDriver != null && trackedPoseDriverOverridden)
            {
                trackedPoseDriver.enabled = trackedPoseDriverWasEnabled;
            }

            trackedPoseDriverOverridden = false;
        }

        private void OnGUI()
        {
            if (!showOnScreenHelp)
            {
                return;
            }

            if (helpStyle == null)
            {
                helpStyle = new GUIStyle(GUI.skin.box)
                {
                    alignment = TextAnchor.UpperLeft,
                    fontSize = 14,
                    wordWrap = true
                };
                helpStyle.normal.textColor = Color.white;
            }

            ControlTarget mode = ResolveMode();
            string modeLabel = mode == ControlTarget.SimulationDevice
                ? "XR Simulation (SimulationCamera)"
                : "Main Camera (резервный режим, AR не симулируется)";

            Transform target = ActiveTransform;
            string positionLabel = target != null
                ? $"Позиция: {target.position.x:F2}, {target.position.y:F2}, {target.position.z:F2}"
                : "Устройство ещё не найдено…";

            string text =
                $"[DEBUG] {modeLabel}\n" +
                "ПКМ — обзор · WASD — ход · Q/E — вниз/вверх · Shift — быстрее\n" +
                positionLabel;

            GUI.Box(new Rect(10f, Screen.height - 80f, 460f, 70f), text, helpStyle);
        }
#else
        private void Awake()
        {
            Destroy(this);
        }
#endif
    }
}

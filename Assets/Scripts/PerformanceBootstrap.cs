using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.ARFoundation;

namespace AetherOutpost.Core
{
    /// <summary>
    /// Настройки производительности, которые применяются автоматически при запуске игры (ничего вешать не нужно).
    ///
    /// Почему было ровно 30 FPS:
    ///  • на Android Unity по умолчанию держит 30 кадров/с (Application.targetFrameRate = -1 → 30 на мобильных);
    ///  • в AR-сцене компонент AR Session с «Match Frame Rate» дополнительно привязывает игру к частоте камеры (30).
    /// Здесь: 60 FPS везде (или частота экрана, если она ниже), без VSync-деления, экран не гаснет во время игры.
    /// В AR-сцене «Match Frame Rate» отключается: картинка камеры по-прежнему 30 кадров/с (так снимает ARCore),
    /// но призраки, поле, UI и анимации рисуются с 60 — движение заметно плавнее.
    /// </summary>
    public static class PerformanceBootstrap
    {
        /// <summary>Целевая частота кадров. 60 — плавно; на слабых телефонах игра сама опустится, сколько потянет.</summary>
        public const int TargetFrameRate = 60;

        /// <summary>false — в AR рисуем с TargetFrameRate, а не с частотой камеры (30).</summary>
        public const bool MatchArCameraFrameRate = false;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Initialize()
        {
            Apply();
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            ConfigureArSessions();
            Apply();
        }

        /// <summary>Применить настройки повторно (например, после включения AR Session).</summary>
        public static void Apply()
        {
            // VSync выключен: иначе частоту задаёт делитель обновления экрана, а targetFrameRate игнорируется.
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = ResolveFrameRate();

            // Экран не гаснет, пока игрок наводит камеру и ждёт врагов.
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
        }

        /// <summary>Отключает «Match Frame Rate» у всех AR Session сцены (включая выключенные).</summary>
        public static void ConfigureArSessions()
        {
            ARSession[] sessions = Object.FindObjectsByType<ARSession>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < sessions.Length; i++)
            {
                if (sessions[i] != null)
                {
                    sessions[i].matchFrameRateRequested = MatchArCameraFrameRate;
                }
            }
        }

        private static int ResolveFrameRate()
        {
            double refresh = Screen.currentResolution.refreshRateRatio.value;
            if (refresh <= 1.0)
            {
                return TargetFrameRate;
            }

            return Mathf.Clamp(Mathf.RoundToInt((float)refresh), 30, TargetFrameRate);
        }
    }
}
